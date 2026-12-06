using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using Invensys.Bmw.Domain;

namespace Invensys.Bmw.Protocol.Hsfz;

public sealed record PacketMetadata(bool Outgoing, Control Control, int Length);

public sealed class HsfzConnection : IDiagnosticTransport
{
    public const int DiagnosticPort = 6801;
    public const byte Tester = 0xF4;
    private readonly TcpClient client;
    private readonly NetworkStream stream;
    private readonly Action<PacketMetadata>? observe;
    private readonly Action<bool, Frame>? capture;
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim exchangeLock = new(1);
    private readonly SemaphoreSlim writeLock = new(1);
    private Channel<Frame>? inbox;
    private readonly Task receiver;
    private int closed;

    private HsfzConnection(TcpClient client, Action<PacketMetadata>? observe, Action<bool, Frame>? capture)
    {
        this.client = client;
        this.observe = observe;
        this.capture = capture;
        stream = client.GetStream();
        receiver = ReceiveAsync();
    }

    public bool IsConnected => Volatile.Read(ref closed) == 0;

    public static async Task<HsfzConnection> ConnectAsync(IPAddress local, IPEndPoint remote, TimeSpan timeout,
        Action<PacketMetadata>? observe, CancellationToken cancellationToken, Action<bool, Frame>? capture = null)
    {
        var client = new TcpClient(new IPEndPoint(local, 0)) { NoDelay = true };
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(timeout);
            await client.ConnectAsync(remote.Address, remote.Port, deadline.Token);
            return new HsfzConnection(client, observe, capture);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            client.Dispose();
            throw new TimeoutException("ENET TCP connection timed out.");
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    public async Task<byte[]> ExchangeAsync(byte target, ReadOnlyMemory<byte> request, ResponseTiming timing,
        Func<ReadOnlyMemory<byte>, bool> isPending, CancellationToken cancellationToken)
    {
        await exchangeLock.WaitAsync(cancellationToken);
        try
        {
            if (!IsConnected)
                throw new IOException("HSFZ connection is closed.");

            var channel = Channel.CreateBounded<Frame>(new BoundedChannelOptions(24) { SingleReader = true });
            Volatile.Write(ref inbox, channel);
            using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
            try
            {
                var body = new byte[request.Length + 2];
                body[0] = Tester;
                body[1] = target;
                request.CopyTo(body.AsMemory(2));
                operation.CancelAfter(timing.P2);
                await SendAsync(new Frame(Control.Diagnostic, body), operation.Token);
                var started = Stopwatch.GetTimestamp();
                while (true)
                {
                    var frame = await channel.Reader.ReadAsync(operation.Token);
                    if ((ushort)frame.Control is >= 0x40 and <= 0x45 or 0xff)
                        throw new IOException($"Gateway rejected HSFZ transfer (0x{(ushort)frame.Control:X4}).");

                    if (frame.Control == Control.Acknowledgement)
                    {
                        if (frame.Body.Length < 2 || frame.Body.Length > body.Length ||
                            !frame.Body.AsSpan().SequenceEqual(body.AsSpan(0, frame.Body.Length)))
                            throw new InvalidDataException("HSFZ acknowledgement does not match the request.");
                        continue;
                    }

                    if (frame.Control != Control.Diagnostic || frame.Body.Length < 3 ||
                        frame.Body[0] != target || frame.Body[1] != Tester)
                        throw new InvalidDataException("Unexpected HSFZ diagnostic response address or control.");

                    var response = frame.Body[2..];
                    if (!isPending(response))
                        return response;
                    if (Stopwatch.GetElapsedTime(started) + timing.P2Extended > TimeSpan.FromSeconds(60))
                        throw new TimeoutException("UDS response-pending limit exceeded.");
                    operation.CancelAfter(timing.P2Extended);
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && !lifetime.IsCancellationRequested)
            {
                Close();
                throw new TimeoutException($"ECU 0x{target:X2} did not respond within its diagnostic timeout.");
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new IOException("ENET connection closed during diagnostic exchange.");
            }
            catch (ChannelClosedException error)
            {
                Close();
                throw new IOException("ENET connection failed during diagnostic exchange.", error.InnerException);
            }
            catch
            {
                Close();
                throw;
            }
            finally
            {
                Volatile.Write(ref inbox, null);
                channel.Writer.TryComplete();
            }
        }
        finally
        {
            exchangeLock.Release();
        }
    }

    private async Task ReceiveAsync()
    {
        try
        {
            while (!lifetime.IsCancellationRequested)
            {
                var frame = await Frame.ReadAsync(stream, lifetime.Token);
                observe?.Invoke(new PacketMetadata(false, frame.Control, frame.Body.Length));
                capture?.Invoke(false, frame);
                if (frame.Control == Control.Alive)
                    await SendAsync(new Frame(Control.Status, [0, Tester]), lifetime.Token);
                else if (frame.Control is not (Control.Status or Control.Terminal15 or Control.Identification))
                {
                    var channel = Volatile.Read(ref inbox);
                    if (channel is null || !channel.Writer.TryWrite(frame))
                        throw new InvalidDataException("Uncorrelated or excessive HSFZ frames.");
                }
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            Volatile.Read(ref inbox)?.Writer.TryComplete(error);
        }
        finally
        {
            Close();
        }
    }

    private async Task SendAsync(Frame frame, CancellationToken cancellationToken)
    {
        await writeLock.WaitAsync(cancellationToken);
        try
        {
            await stream.WriteAsync(frame.Encode(), cancellationToken);
            observe?.Invoke(new PacketMetadata(true, frame.Control, frame.Body.Length));
            capture?.Invoke(true, frame);
        }
        finally
        {
            writeLock.Release();
        }
    }

    private void Close()
    {
        if (Interlocked.Exchange(ref closed, 1) != 0)
            return;
        lifetime.Cancel();
        client.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        Close();
        await receiver;
        await exchangeLock.WaitAsync();
        exchangeLock.Release();
    }
}
