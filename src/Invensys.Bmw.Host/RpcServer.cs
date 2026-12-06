using System.Collections.Concurrent;
using System.Text.Json;
using Invensys.Bmw.Application;
using Invensys.Bmw.Contracts;
using Serilog;

namespace Invensys.Bmw.Host;

internal sealed class RpcWriter(Stream output) : INotifications
{
    public const int MaxFrame = WireLimits.MaxFrameBytes;
    private readonly SemaphoreSlim writeLock = new(1);
    private readonly CancellationTokenSource brokenPipe = new();
    public CancellationToken TransportFailure => brokenPipe.Token;

    public Task PublishAsync(string method, object value, CancellationToken ct) =>
        WriteAsync(new { jsonrpc = "2.0", method, @params = value }, ct);

    public async Task WriteAsync(object value, CancellationToken ct)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, WireJson.Options);
        if (bytes.Length > MaxFrame)
            throw new RpcException(-32002, "Response exceeds the IPC frame limit.");
        Array.Resize(ref bytes, bytes.Length + 1);
        bytes[^1] = (byte)'\n';
        await writeLock.WaitAsync(ct);
        try
        {
            ct.ThrowIfCancellationRequested();
            await output.WriteAsync(bytes, TransportFailure);
            await output.FlushAsync(TransportFailure);
        }
        catch (IOException) { await brokenPipe.CancelAsync(); throw; }
        finally { writeLock.Release(); }
    }
}

internal sealed class RpcServer(Operations operations, RpcWriter writer)
{
    private static readonly JsonElement EmptyParameters = JsonSerializer.SerializeToElement(new { });
    private readonly ConcurrentDictionary<string, CancellationTokenSource> requests = new(StringComparer.Ordinal);
    private readonly List<Task> active = [];

    public async Task RunAsync(Stream input, CancellationToken cancellationToken)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, writer.TransportFailure);
        var buffer = new byte[16 * 1024];
        using var line = new MemoryStream();
        try
        {
            while (await input.ReadAsync(buffer, lifetime.Token) is var length && length > 0)
            {
                var offset = 0;
                while (offset < length)
                {
                    var newline = Array.IndexOf(buffer, (byte)'\n', offset, length - offset);
                    var count = (newline < 0 ? length : newline) - offset;
                    if (line.Length + count > RpcWriter.MaxFrame)
                    {
                        await ErrorAsync(null, -32600, "IPC input exceeds the frame limit.");
                        return;
                    }
                    line.Write(buffer, offset, count);
                    if (newline < 0)
                        break;
                    await AcceptAsync(line.ToArray(), lifetime.Token);
                    line.SetLength(0);
                    offset = newline + 1;
                }
            }
        }
        finally
        {
            await lifetime.CancelAsync();
            await Task.WhenAll(active);
        }
    }

    private async Task AcceptAsync(byte[] line, CancellationToken ct)
    {
        JsonDocument document;
        try { document = JsonDocument.Parse(line); }
        catch (JsonException)
        {
            await ErrorAsync(null, -32700, "Invalid JSON.");
            return;
        }

        using (document)
        {
            var value = document.RootElement;
            if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty("jsonrpc", out var version) ||
                version.ValueKind != JsonValueKind.String || version.GetString() != "2.0" ||
                !value.TryGetProperty("method", out var methodValue) || methodValue.ValueKind != JsonValueKind.String)
            {
                await ErrorAsync(null, -32600, "Invalid JSON-RPC request.");
                return;
            }
            var method = methodValue.GetString()!;
            var parameters = value.TryGetProperty("params", out var provided) ? provided : EmptyParameters;
            if (!value.TryGetProperty("id", out var idValue))
            {
                if (method == "$/cancelRequest" && parameters.ValueKind == JsonValueKind.Object &&
                    parameters.TryGetProperty("id", out var key) && key.ValueKind == JsonValueKind.String &&
                    requests.TryGetValue(key.GetString()!, out var source))
                {
                    try { await source.CancelAsync(); }
                    catch (ObjectDisposedException) { }
                }
                return;
            }
            var id = idValue.ValueKind == JsonValueKind.String ? idValue.GetString() : null;
            if (id is not { Length: > 0 and <= 80 } || parameters.ValueKind != JsonValueKind.Object)
            {
                await ErrorAsync(id, -32600, "Use a string ID and an object for operation parameters.");
                return;
            }
            if (requests.Count >= 32)
            {
                await ErrorAsync(id, -32003, "Too many outstanding requests.");
                return;
            }
            var operation = CancellationTokenSource.CreateLinkedTokenSource(ct);
            if (!requests.TryAdd(id, operation))
            {
                operation.Dispose();
                await ErrorAsync(null, -32600, "Request ID is already active.");
                return;
            }
            active.RemoveAll(task => task.IsCompletedSuccessfully);
            active.Add(HandleAsync(id, method, parameters.Clone(), operation));
        }
    }

    private async Task HandleAsync(string id, string method, JsonElement parameters, CancellationTokenSource operation)
    {
        try
        {
            var result = await operations.DispatchAsync(method, parameters, operation.Token);
            await writer.WriteAsync(new { jsonrpc = "2.0", id, result }, CancellationToken.None);
        }
        catch (OperationCanceledException) { await ErrorAsync(id, -32800, "Operation cancelled."); }
        catch (RpcException error) { await ErrorAsync(id, error.Code, error.Message); }
        catch (JsonException) { await ErrorAsync(id, -32602, "Invalid operation parameters."); }
        catch (OperationRejectedException error) { await ErrorAsync(id, -32010, error.Message); }
        catch (TimeoutException error) { await ErrorAsync(id, -32011, error.Message); }
        catch (Exception error) when (error is IOException or InvalidDataException or System.Net.Sockets.SocketException)
        {
            Log.Warning("Diagnostic request {Method} failed with {FailureType}", method, error.GetType().Name);
            await ErrorAsync(id, -32012, "The diagnostic connection or response was invalid. Check the connection and try a new read.");
        }
        catch (Exception error)
        {
            Log.Error("Request {Method} failed with {FailureType}", method, error.GetType().Name);
            await ErrorAsync(id, -32603, "Internal application error.");
        }
        finally
        {
            requests.TryRemove(id, out _);
            operation.Dispose();
        }
    }

    private Task ErrorAsync(string? id, int code, string message) =>
        writer.WriteAsync(new { jsonrpc = "2.0", id, error = new { code, message } }, CancellationToken.None);
}
