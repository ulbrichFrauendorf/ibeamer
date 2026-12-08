using System.Text;
using System.Text.Json;
using iBeamer.Host;
using NUnit.Framework;

namespace iBeamer.Tests.Functional;

public sealed class RpcWriterTests
{
    [Test]
    public async Task CancellationDuringWriteDoesNotBreakTheNextFrame()
    {
        using var request = new CancellationTokenSource();
        await using var stream = new CancelDuringFirstWrite(request);
        var writer = new RpcWriter(stream);
        await writer.PublishAsync("diagnostics.progress", new { completed = 1 }, request.Token);
        await writer.WriteAsync(new { jsonrpc = "2.0", id = "next", result = true }, CancellationToken.None);
        var output = Encoding.UTF8.GetString(stream.ToArray());
        var lines = output.Split('\n');
        using var first = JsonDocument.Parse(lines[0]);
        using var second = JsonDocument.Parse(lines[1]);
        Assert.Multiple(() =>
        {
            Assert.That(request.IsCancellationRequested, Is.True);
            Assert.That(lines, Has.Length.EqualTo(3));
            Assert.That(lines[^1], Is.Empty);
            Assert.That(first.RootElement.GetProperty("method").GetString(), Is.EqualTo("diagnostics.progress"));
            Assert.That(second.RootElement.GetProperty("id").GetString(), Is.EqualTo("next"));
        });
    }

    private sealed class CancelDuringFirstWrite(CancellationTokenSource request) : MemoryStream
    {
        private bool first = true;

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (first)
            {
                first = false;
                var halfway = buffer.Length / 2;
                await base.WriteAsync(buffer[..halfway], cancellationToken);
                request.Cancel();
                buffer = buffer[halfway..];
            }
            await base.WriteAsync(buffer, cancellationToken);
        }
    }
}
