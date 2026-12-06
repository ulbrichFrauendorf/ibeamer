using System.Globalization;
using System.Threading.Channels;
using Invensys.Bmw.Protocol.Hsfz;
using Serilog;

namespace Invensys.Bmw.Host;

internal sealed class SimulatorCapture : IAsyncDisposable
{
    private const int MaxFrames = 2_000;
    private const int MaxEstimatedBytes = 8 * 1024 * 1024;
    private readonly Channel<string> frames = Channel.CreateBounded<string>(64);
    private readonly Task writer;
    private int count;
    private int lost;
    private int estimatedBytes;

    public SimulatorCapture(string localStorage)
    {
        var directory = Path.Combine(localStorage, "captures");
        Directory.CreateDirectory(directory);
        writer = WriteAsync(Path.Combine(directory, $"simulator-{Guid.NewGuid():N}.hsfz.txt"));
    }

    public void Record(bool outgoing, Frame frame)
    {
        if (Interlocked.Increment(ref count) > MaxFrames ||
            Interlocked.Add(ref estimatedBytes, 64 + (Frame.HeaderSize + frame.Body.Length) * 2) > MaxEstimatedBytes)
        {
            Interlocked.Increment(ref lost);
            return;
        }
        var line = string.Create(CultureInfo.InvariantCulture,
            $"{DateTimeOffset.UtcNow:O} {(outgoing ? "tx" : "rx")} {Convert.ToHexString(frame.Encode())}");
        if (!frames.Writer.TryWrite(line))
            Interlocked.Increment(ref lost);
    }

    private async Task WriteAsync(string filename)
    {
        try
        {
            await using var output = new StreamWriter(new FileStream(filename, FileMode.CreateNew, FileAccess.Write,
                FileShare.Read, bufferSize: 4096, useAsync: true));
            await output.WriteLineAsync("# Invensys BMW simulator HSFZ capture v1");
            await foreach (var line in frames.Reader.ReadAllAsync())
                await output.WriteLineAsync(line);
            await output.WriteLineAsync($"# omitted frames: {Volatile.Read(ref lost)}");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Warning("Simulator capture failed with {FailureType}", error.GetType().Name);
            frames.Writer.TryComplete();
        }
    }

    public async ValueTask DisposeAsync()
    {
        frames.Writer.TryComplete();
        await writer;
    }
}
