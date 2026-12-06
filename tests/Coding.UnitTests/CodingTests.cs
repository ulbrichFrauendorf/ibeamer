using Invensys.Bmw.Coding;
using Invensys.Bmw.Contracts;
using NUnit.Framework;

namespace Coding.UnitTests;

public sealed class CodingTests
{
    private static CodingSnapshot Create(string hex = "012A0064FF", string version = "1.0") =>
        new(Guid.NewGuid(), DateTimeOffset.UtcNow,
            new VehicleInfo("ZZZ00000000000001", VehicleMode.Simulator, null, null, "127.0.0.1", 16, "HSFZ"),
            new EcuTarget(160, "SIM FEM", "Fixture"), "SIM-FEM", "SIM-CAFD", version, "SIM-SW-1", hex);

    [Test]
    public void ExactMatchDecodesMaskScalingAndUnknownBytes()
    {
        var decoded = CodingDecoder.Decode(Create(), CodingDecoder.SimulatorDefinition);
        Assert.Multiple(() =>
        {
            Assert.That(decoded.Outcome, Is.EqualTo(Outcome.Available));
            Assert.That(decoded.Parameters.Select(row => row.Value), Is.EqualTo(new[] { "Enabled", "42", "10.0" }));
            Assert.That(decoded.UnmappedOffsets, Is.EqualTo(new[] { 4 }));
        });
    }

    [TestCase("012A0064FF", "2.0", Outcome.Unsupported)]
    [TestCase("01", "1.0", Outcome.Invalid)]
    [TestCase("xyz", "1.0", Outcome.Invalid)]
    public void UnknownOrMalformedDataRemainsExplicit(string raw, string version, Outcome expected) =>
        Assert.That(CodingDecoder.Decode(Create(raw, version), CodingDecoder.SimulatorDefinition).Outcome, Is.EqualTo(expected));

    [Test]
    public void ComparesRawAndParameterValues()
    {
        var before = Create();
        var after = Create("002A0064FF");
        var definition = CodingDecoder.SimulatorDefinition;
        var difference = CodingDecoder.Compare(before, after, CodingDecoder.Decode(before, definition), CodingDecoder.Decode(after, definition));
        Assert.Multiple(() =>
        {
            Assert.That(difference.VersionMismatch, Is.False);
            Assert.That(difference.Parameters.Single().Before, Is.EqualTo("Enabled"));
            Assert.That(difference.Parameters.Single().After, Is.EqualTo("Disabled"));
            Assert.That(difference.Bytes.Single(), Is.EqualTo(new ByteDifference(0, "01", "00")));
        });
    }

    [Test]
    public void RejectsOutOfRangeDefinitions()
    {
        var definition = CodingDecoder.SimulatorDefinition with
        {
            Parameters = [new ParameterDefinition("bad", "Bad", "Group", null, int.MaxValue, 4, "unsigned-be")]
        };
        Assert.That(CodingDecoder.Validate(definition), Is.Not.Empty);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void MissingDefinitionDoesNotCreateParameterDifferences(bool reverse)
    {
        var original = Create();
        var unknown = Create(version: "2.0");
        var before = reverse ? unknown : original;
        var after = reverse ? original : unknown;
        var definition = CodingDecoder.SimulatorDefinition;
        var comparison = CodingDecoder.Compare(before, after, CodingDecoder.Decode(before, definition), CodingDecoder.Decode(after, definition));
        Assert.Multiple(() =>
        {
            Assert.That(comparison.VersionMismatch, Is.True);
            Assert.That(comparison.ParameterOutcome, Is.EqualTo(Outcome.Unsupported));
            Assert.That(comparison.Parameters, Is.Empty);
            Assert.That(comparison.Bytes, Is.Empty);
        });
        var changed = unknown with { RawHex = "002A0064FF" };
        comparison = CodingDecoder.Compare(original, changed, CodingDecoder.Decode(original, definition), CodingDecoder.Decode(changed, null));
        Assert.That(comparison.Bytes, Has.Length.EqualTo(1));
    }

    [Test]
    public void ComparesRealAdditionsAndRemovalsWhenBothSnapshotsDecode()
    {
        var before = Create();
        var after = Create(version: "2.0");
        var previous = CodingDecoder.SimulatorDefinition;
        var next = previous with { Version = "2.0", Parameters = [previous.Parameters[0] with { Id = "Replacement" }] };
        var comparison = CodingDecoder.Compare(before, after, CodingDecoder.Decode(before, previous), CodingDecoder.Decode(after, next));
        Assert.That(comparison.Parameters, Does.Contain(new ParameterDifference("Replacement", null, "Enabled")));
        Assert.That(comparison.Parameters, Does.Contain(new ParameterDifference("SIM_WELCOME_LIGHT", "Enabled", null)));
        after = after with { RawHex = "bad hex" };
        comparison = CodingDecoder.Compare(before, after, CodingDecoder.Decode(before, previous), CodingDecoder.Decode(after, next));
        Assert.That(comparison.RawOutcome, Is.EqualTo(Outcome.Invalid));
        Assert.That(comparison.Parameters, Is.Empty);
    }
}
