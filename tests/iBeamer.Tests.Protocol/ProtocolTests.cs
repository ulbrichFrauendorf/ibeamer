using iBeamer.Domain;
using iBeamer.Protocol.Hsfz;
using iBeamer.Protocol.Uds;
using NUnit.Framework;

namespace iBeamer.Tests.Protocol;

public sealed class ProtocolTests
{
    private static CancellationToken Ct => TestContext.CurrentContext.CancellationToken;

    [Test]
    public async Task BigEndianFrameRoundTripsAndReadsMultipleFrames()
    {
        var frame = new Frame(Control.Diagnostic, [0xf4, 0x10, 0x22, 0xf1, 0x90]);
        var wire = frame.Encode();
        Assert.That(Convert.ToHexString(wire), Is.EqualTo("000000050001F41022F190"));
        await using var stream = new FragmentingStream([.. wire, .. new Frame(Control.Alive, []).Encode()]);
        Assert.That((await Frame.ReadAsync(stream, Ct)).Body, Is.EqualTo(frame.Body));
        Assert.That((await Frame.ReadAsync(stream, Ct)).Control, Is.EqualTo(Control.Alive));
    }

    [Test]
    public void DatagramRejectsTruncationAndOversize()
    {
        Assert.That(() => Frame.Decode([0,0,0,1,0,1]), Throws.TypeOf<InvalidDataException>());
        Assert.That(() => Frame.Decode([0,1,0,1,0,1]), Throws.TypeOf<InvalidDataException>());
    }

    [Test]
    public async Task StatusByteAndMaskArePreserved()
    {
        var wire = new ReplyTransport([0x59, 2, 0x7f, 0x12, 0x34, 0x56, 0xa9]);
        var client = new UdsClient(wire, false, ResponseTiming.Default);
        var result = await client.ReadFaultsAsync(0x10, 8, Ct);
        Assert.Multiple(() =>
        {
            Assert.That(wire.Request, Is.EqualTo(new byte[] { 0x19, 2, 8 }));
            Assert.That(result.AvailabilityMask, Is.EqualTo(0x7f));
            Assert.That(result.Records.Single().Code, Is.EqualTo(0x123456));
            Assert.That(result.Records.Single().Status.HasFlag(DtcStatus.WarningIndicatorRequested), Is.True);
            Assert.That((byte)result.Records.Single().Status, Is.EqualTo(0xa9));
        });
    }

    [Test]
    public void RejectsWrongPositiveServiceMalformedRecordsAndSimDidOnLive()
    {
        var wire = new ReplyTransport([0x59, 2, 0xff, 1, 2]);
        var client = new UdsClient(wire, false, ResponseTiming.Default);
        Assert.That(async () => await client.ReadFaultsAsync(0x10, 0xff, Ct), Throws.TypeOf<InvalidDataException>());
        Assert.That(async () => await client.ReadVinAsync(0x10, Ct), Throws.TypeOf<InvalidDataException>());
        Assert.That(async () => await client.ReadDataAsync(0x10, DataIdentifier.SimulatorCoding, Ct), Throws.TypeOf<InvalidOperationException>());
        Assert.That(async () => await client.ReadDataAsync(0x10, DataIdentifier.SimulatorTemperatures, Ct), Throws.TypeOf<InvalidOperationException>());
        Assert.That(async () => await client.ClearSimulatorFaultGroupAsync(0x10, Ct), Throws.TypeOf<InvalidOperationException>());
    }

    [Test]
    public void NegativeResponseReportsUnsupported()
    {
        var client = new UdsClient(new ReplyTransport([0x7f, 0x19, 0x12]), false, ResponseTiming.Default);
        var error = Assert.ThrowsAsync<UdsNegativeException>(() => client.ReadFaultsAsync(0x10, 0xff, Ct));
        Assert.That(error!.Unsupported, Is.True);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task FaultDetailsMustMatchTheRequestedSyntheticRecord(bool extended)
    {
        byte[] header = [0x59, extended ? (byte)6 : (byte)4, 0x12, 0x34, 0x56, 0x08];
        Task<byte[]?> Read(byte[] reply) => new UdsClient(new ReplyTransport(reply), true, ResponseTiming.Default)
            .ReadFaultRecordAsync(0xa0, 0x123456, 1, extended, Ct);
        Assert.That(await Read(header), Is.Null);
        byte[] matching = [.. header, 1, 42];
        Assert.That(await Read(matching), Is.EqualTo(matching));
        Assert.That(async () => await Read([.. header, 2, 42]), Throws.TypeOf<InvalidDataException>());
        Assert.That(async () => await Read([.. header, 1]), Throws.TypeOf<InvalidDataException>());
        header[4] = 0x57;
        Assert.That(async () => await Read([.. header, 1, 42]), Throws.TypeOf<InvalidDataException>());
    }

    [Test]
    public async Task SessionTimingIsTakenFromTheEcu()
    {
        var wire = new ReplyTransport([0x50, 3, 0, 50, 1, 244]);
        var client = new UdsClient(wire, false, ResponseTiming.Default);
        var timing = await client.StartReadSessionAsync(0x10, true, Ct);
        Assert.That(timing, Is.EqualTo(new ResponseTiming(TimeSpan.FromMilliseconds(50), TimeSpan.FromSeconds(5))));
    }

    private sealed class FragmentingStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(buffer.Length, 2)], cancellationToken);
    }

    private sealed class ReplyTransport(byte[] response) : IDiagnosticTransport
    {
        public byte[]? Request { get; private set; }
        public bool IsConnected => true;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public Task<byte[]> ExchangeAsync(byte target, ReadOnlyMemory<byte> request, ResponseTiming timing,
            Func<ReadOnlyMemory<byte>, bool> isPending, CancellationToken cancellationToken)
        {
            Request = request.ToArray();
            return Task.FromResult(response);
        }
    }
}
