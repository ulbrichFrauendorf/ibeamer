using iBeamer.Contracts;
using iBeamer.Diagnostics;
using iBeamer.Protocol.Uds;
using NUnit.Framework;

namespace iBeamer.Tests.Diagnostics;

public sealed class TemperatureTelemetryTests
{
    [Test]
    public async Task StandardReadsOnlyAdvertisedChannelsAndRejectsMalformedTemperature()
    {
        List<DataIdentifier> requests = [];
        var readings = await TemperatureTelemetry.ReadStandardAsync((address, did) =>
        {
            Assert.That(address, Is.EqualTo(0x12));
            requests.Add(did);
            return Task.FromResult<FeatureResult<byte[]>>(did switch
            {
                DataIdentifier.ObdSupported01To20 => new(Outcome.Available, [0x08, 0, 0, 0]),
                DataIdentifier.ObdEngineCoolant => new(Outcome.Available, [29]),
                DataIdentifier.ObdSupported41To60 => new(Outcome.Available, [0, 0, 0, 0x10]),
                DataIdentifier.ObdEngineOil => new(Outcome.Available, [91, 0]),
                _ => throw new InvalidOperationException("Unexpected temperature request.")
            });
        });
        var channels = readings.ToDictionary(reading => reading.Id);
        Assert.Multiple(() =>
        {
            Assert.That(channels["engine-coolant"].Celsius, Is.EqualTo(-11m));
            Assert.That(channels["intake-air"].Outcome, Is.EqualTo(Outcome.Unsupported));
            Assert.That(channels["engine-oil"].Outcome, Is.EqualTo(Outcome.Invalid));
            Assert.That(channels["gearbox-fluid"].Celsius, Is.Null);
            Assert.That(channels["gearbox-fluid"].Outcome, Is.EqualTo(Outcome.Unsupported));
            Assert.That(requests, Has.Count.EqualTo(4));
        });
    }
}
