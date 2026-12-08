using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using iBeamer.Protocol.Hsfz;

namespace iBeamer.EcuSimulator;

[Flags]
public enum Scenario
{
    Healthy = 0, Faults = 1, ReturningFaults = 2, Partial = 4, Pending = 8, Fragmented = 16,
    DisconnectOnClear = 32, Unsupported = 64, Delayed = 128, InvalidLength = 256, WrongAck = 512,
    VersionMismatch = 1024, MissingDefinition = 2048, MalformedCoding = 4096, Unsafe = 8192,
    DisconnectedModule = 16384, IgnitionOff = 32768, LowVoltage = 65536,
    VerificationTimeout = 131072, NewFaultAfterClear = 262144, IdentificationTimeout = 524288,
    UnsupportedHardwareId = 1048576, RejectClear = 2097152, TemperatureGaps = 4194304
}

public sealed class Simulator : IAsyncDisposable
{
    public const string Vin = "ZZZ00000000000001";
    private readonly TcpListener listener;
    private readonly UdpClient udp;
    private readonly Scenario scenario;
    private readonly CancellationTokenSource stopping = new();
    private readonly Task tcpLoop;
    private readonly Task udpLoop;
    private readonly List<Task> clients = [];
    private readonly object faultLock = new();
    private readonly Dictionary<byte, byte[]> faults;
    private int returningReadCountdown;
    private int verificationReadCountdown;
    private int temperatureFrame;

    public Simulator(int tcpPort = 0, int udpPort = 0, Scenario scenario = Scenario.Faults)
    {
        this.scenario = scenario;
        faults = new()
        {
            [0x10] = [],
            [0xa0] = scenario.HasFlag(Scenario.Faults) ? [0xaa, 0x10, 0x01, 0x2f, 0xaa, 0x10, 0x02, 0x28] : [],
            [0xa1] = scenario.HasFlag(Scenario.Faults) ? [0xbb, 0x20, 0x01, 0x24] : [],
            [0xa2] = []
        };
        udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, udpPort));
        listener = new TcpListener(IPAddress.Loopback, tcpPort);
        try { listener.Start(); }
        catch { udp.Dispose(); throw; }
        tcpLoop = AcceptAsync();
        udpLoop = DiscoverAsync();
    }

    public int TcpPort => ((IPEndPoint)listener.LocalEndpoint).Port;
    public int UdpPort => ((IPEndPoint)udp.Client.LocalEndPoint!).Port;

    private async Task DiscoverAsync()
    {
        try
        {
            var response = new Frame(Control.Identification,
                Encoding.ASCII.GetBytes($"DIAGADR10BMWMAC000000000000BMWVIN{Vin}")).Encode();
            while (!stopping.IsCancellationRequested)
            {
                var request = await udp.ReceiveAsync(stopping.Token);
                if (request.Buffer.AsSpan().SequenceEqual(new Frame(Control.Identification, []).Encode()))
                    await udp.SendAsync(response, request.RemoteEndPoint, stopping.Token);
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested) { }
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (!stopping.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(stopping.Token);
                clients.RemoveAll(task => task.IsCompletedSuccessfully);
                clients.Add(ServeAsync(client));
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested) { }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using (client)
        {
            client.NoDelay = true;
            try
            {
                var stream = client.GetStream();
                while (!stopping.IsCancellationRequested)
                {
                    var frame = await Frame.ReadAsync(stream, stopping.Token);
                    if (frame.Control != Control.Diagnostic || frame.Body.Length < 3 || frame.Body[0] != HsfzConnection.Tester)
                        return;
                    var target = frame.Body[1];
                    var request = frame.Body[2..];
                    if (target == 0xa1 && scenario.HasFlag(Scenario.DisconnectedModule))
                        return;
                    var ack = new Frame(Control.Acknowledgement, frame.Body).Encode();
                    if (scenario.HasFlag(Scenario.WrongAck))
                        ack[7] ^= 1;
                    if (scenario.HasFlag(Scenario.InvalidLength))
                    {
                        BinaryPrimitives.WriteUInt32BigEndian(ack, Frame.MaxBody + 1);
                        await WriteAsync(stream, ack);
                        return;
                    }
                    if (target == 0xa1 && scenario.HasFlag(Scenario.Partial))
                    {
                        await WriteAsync(stream, ack);
                        continue;
                    }
                    if ((target == 0xa0 && scenario.HasFlag(Scenario.IdentificationTimeout) && request is [0x22, 0xf1, 0x91]) ||
                        (target == 0xa0 && request is [0x19, 0x02, _] && IsVerificationTimeout()))
                    {
                        await WriteAsync(stream, ack);
                        continue;
                    }
                    if (scenario.HasFlag(Scenario.DisconnectOnClear) && request[0] == 0x14)
                    {
                        _ = Reply(target, request);
                        await WriteAsync(stream, ack);
                        return;
                    }
                    var response = Reply(target, request);
                    var final = Response(target, response);
                    if (scenario.HasFlag(Scenario.Pending) && request[0] == 0x19)
                    {
                        await WriteAsync(stream, [.. ack, .. Response(target, [0x7f, request[0], 0x78])]);
                        await Task.Delay(90, stopping.Token);
                        await WriteAsync(stream, final);
                    }
                    else if (scenario.HasFlag(Scenario.Delayed) && request[0] == 0x19)
                    {
                        await WriteAsync(stream, ack);
                        await Task.Delay(250, stopping.Token);
                        await WriteAsync(stream, final);
                    }
                    else
                        await WriteAsync(stream, [.. ack, .. final]);
                }
            }
            catch (Exception error) when (error is IOException or SocketException or OperationCanceledException) { }
        }
    }

    private async Task WriteAsync(NetworkStream stream, byte[] bytes)
    {
        if (scenario.HasFlag(Scenario.Fragmented))
        {
            await stream.WriteAsync(bytes.AsMemory(0, 3), stopping.Token);
            await Task.Delay(3, stopping.Token);
            await stream.WriteAsync(bytes.AsMemory(3), stopping.Token);
        }
        else
            await stream.WriteAsync(bytes, stopping.Token);
    }

    private static byte[] Response(byte target, byte[] response) =>
        new Frame(Control.Diagnostic, [target, HsfzConnection.Tester, .. response]).Encode();

    private byte[] Reply(byte target, byte[] request)
    {
        if (!faults.ContainsKey(target))
            return [0x7f, request[0], 0x25];
        if (target == 0xa1 && scenario.HasFlag(Scenario.Unsupported) && request[0] == 0x19)
            return [0x7f, 0x19, 0x11];
        return request switch
        {
            [0x22, 0xf1, 0x90] => [0x62, 0xf1, 0x90, .. Encoding.ASCII.GetBytes(Vin)],
            [0x22, 0xf1, 0x91] when scenario.HasFlag(Scenario.UnsupportedHardwareId) => [0x7f, 0x22, 0x31],
            [0x22, 0xf1, 0x91] => [0x62, 0xf1, 0x91, .. "SIM-HW-1"u8],
            [0x22, 0xf1, 0x88] => [0x62, 0xf1, 0x88, .. "SIM-SW-1"u8],
            [0x22, 0xfd, 0x01] when target == 0xa0 => [0x62, 0xfd, 0x01, .. Encoding.ASCII.GetBytes(CodingVersion())],
            [0x22, 0xfd, 0x02] when target == 0x10 => [0x62, 0xfd, 0x02,
                (byte)(scenario.HasFlag(Scenario.Unsafe) ? 1 : 0),
                (byte)(scenario.HasFlag(Scenario.IgnitionOff) ? 0 : 1),
                (byte)(scenario.HasFlag(Scenario.LowVoltage) ? 95 : 126)],
            [0x22, 0xfd, 0x03] when target == 0x10 => [0x62, 0xfd, 0x03,
                .. """{"chassis":"F30 (simulated)","typeCode":"SIM1","productionDate":"2014-06","equipment":["SIM-LIGHT","SIM-MIRROR"],"paint":"SIM-BLUE","upholstery":"SIM-CLOTH"}"""u8],
            [0x22, 0xfd, 0x04] when target == 0x10 => [0x62, 0xfd, 0x04,
                .. """{"factory":"SIM-14-06","current":"SIM-25-03","last":"SIM-24-11"}"""u8],
            [0x22, 0xfd, 0x05] when target == 0xa0 => scenario.HasFlag(Scenario.MalformedCoding)
                ? [0x62, 0xfd, 0x05, 1] : [0x62, 0xfd, 0x05, 0x01, 0x2a, 0x00, 0x64, 0xff],
            [0x22, 0xfd, 0x06] when target == 0x10 => [0x62, 0xfd, 0x06, 0x10, 0xa0, 0xa1, 0xa2],
            [0x22, 0xfd, 0x07] => ReadTemperatures(target),
            [0x22, _, _] => [0x7f, 0x22, 0x31],
            [0x19, 0x02, var mask] => ReadFaults(target, mask),
            [0x19, 0x04 or 0x06, var high, var mid, var low, 0x01] =>
                ReadDetail(target, request[1], high, mid, low),
            [0x14, 0xff, 0xff, 0xff] when scenario.HasFlag(Scenario.RejectClear) => [0x7f, 0x14, 0x22],
            [0x14, 0xff, 0xff, 0xff] => Clear(target),
            [0x10, 0x01 or 0x03] => [0x50, request[1], 0x00, 0x32, 0x01, 0xf4],
            [0x3e, 0] => [0x7e, 0],
            _ => [0x7f, request[0], 0x11]
        };
    }

    private string CodingVersion() => scenario.HasFlag(Scenario.VersionMismatch) ? "SIM-CAFD|2.0" :
        scenario.HasFlag(Scenario.MissingDefinition) ? "SIM-UNKNOWN|1.0" : "SIM-CAFD|1.0";

    private byte[] ReadTemperatures(byte target)
    {
        if (target == 0x10)
            Interlocked.Increment(ref temperatureFrame);
        var delta = (short)((Volatile.Read(ref temperatureFrame) - 1) % 20);
        var gaps = scenario.HasFlag(Scenario.TemperatureGaps);
        (byte Channel, short Tenths)[] channels = target switch
        {
            0x10 => [(1, 412)],
            0xa0 when !gaps => [(1, 389)],
            0xa1 => [(1, (short)(895 + delta)), (2, (short)(962 + delta)), (3, -35), (4, 541)],
            0xa2 when gaps => [(1, (short)(738 + delta))],
            0xa2 => [(1, (short)(738 + delta)), (2, 615)],
            _ => []
        };
        if (channels.Length == 0)
            return [0x7f, 0x22, 0x31];
        var reply = new byte[4 + 3 * channels.Length];
        reply[0] = 0x62;
        reply[1] = 0xfd;
        reply[2] = 0x07;
        reply[3] = 1;
        for (var index = 0; index < channels.Length; index++)
        {
            var offset = 4 + 3 * index;
            reply[offset] = channels[index].Channel;
            BinaryPrimitives.WriteInt16BigEndian(reply.AsSpan(offset + 1), channels[index].Tenths);
        }
        return reply;
    }

    private byte[] ReadFaults(byte target, byte mask)
    {
        lock (faultLock)
        {
            List<byte> response = [0x59, 0x02, 0xff];
            if (target == 0xa0 && returningReadCountdown > 0 && --returningReadCountdown == 0)
                faults[target] = scenario.HasFlag(Scenario.NewFaultAfterClear) ? [0xcc, 0x30, 0x01, 0x2f] : [0xaa, 0x10, 0x01, 0x2f];
            var memory = faults[target];
            for (var offset = 0; offset < memory.Length; offset += 4)
                if ((memory[offset + 3] & mask) != 0)
                    response.AddRange(memory.AsSpan(offset, 4));
            return response.ToArray();
        }
    }

    private byte[] ReadDetail(byte target, byte subfunction, byte high, byte mid, byte low)
    {
        lock (faultLock)
        {
            var memory = faults[target];
            for (var offset = 0; offset < memory.Length; offset += 4)
                if (memory[offset] == high && memory[offset + 1] == mid && memory[offset + 2] == low)
                    return [0x59, subfunction, high, mid, low, memory[offset + 3], 1, 0x2a];
            return [0x7f, 0x19, 0x31];
        }
    }

    private bool IsVerificationTimeout()
    {
        lock (faultLock)
            return verificationReadCountdown > 0 && --verificationReadCountdown == 0;
    }

    private byte[] Clear(byte target)
    {
        lock (faultLock)
        {
            if (target == 0xa0)
            {
                if (scenario.HasFlag(Scenario.ReturningFaults) || scenario.HasFlag(Scenario.NewFaultAfterClear))
                    returningReadCountdown = 2;
                if (scenario.HasFlag(Scenario.VerificationTimeout))
                    verificationReadCountdown = 2;
            }
            faults[target] = [];
        }
        return [0x54];
    }

    public async ValueTask DisposeAsync()
    {
        await stopping.CancelAsync();
        await Task.WhenAll(tcpLoop, udpLoop);
        listener.Stop();
        udp.Dispose();
        await Task.WhenAll(clients);
        stopping.Dispose();
    }
}
