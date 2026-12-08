using iBeamer.EcuSimulator;
using iBeamer.Application;
using iBeamer.Contracts;
using iBeamer.Diagnostics;
using NUnit.Framework;

namespace iBeamer.Tests.Integration;

public sealed class SocketTests
{
    private static CancellationToken Ct => TestContext.CurrentContext.CancellationToken;

    [Test]
    public async Task DiscoversLoopbackAndReadsVinAndFaultsAcrossFragmentedPendingFrames()
    {
        await using var simulator = new Simulator(scenario: Scenario.Faults | Scenario.Fragmented | Scenario.Pending);
        await using var service = new VehicleDiagnostics();
        var result = await service.DiscoverAsync(new DiscoverRequest(VehicleMode.Simulator, Port: simulator.UdpPort), Ct);
        Assert.That(result.Single().Vin, Is.EqualTo(Simulator.Vin));
        await ConnectAsync(service, simulator);
        var identified = await service.IdentifyEcuAsync(0xa0, Ct);
        var faults = await service.ReadFaultsAsync(new FaultReadRequest(0xa0), true, Ct);
        var hardware = await service.ReadDetailsAsync(new FaultDetailRequest(0xa0, "AA1001", 1, "snapshot"), Ct);
        var coding = await service.ReadCodingAsync(0xa0, Ct);
        Assert.Multiple(() =>
        {
            Assert.That(identified.Hardware, Is.EqualTo("SIM-HW-1"));
            Assert.That(faults.Faults.Select(fault => fault.Code), Is.EqualTo(new[] { "AA1001", "AA1002" }));
            Assert.That(hardware.Outcome, Is.EqualTo(Outcome.Available));
            Assert.That(coding.Value!.RawHex, Is.EqualTo("012A0064FF"));
        });
    }

    [Test]
    public async Task ReadsTemperaturesAcrossEcusAndDistinguishesMissingChannels()
    {
        await using var simulator = new Simulator(scenario: Scenario.Fragmented | Scenario.TemperatureGaps);
        await using var service = new VehicleDiagnostics();
        var connection = await ConnectAsync(service, simulator);
        var sample = await service.ReadTemperaturesAsync(Ct);
        var channels = sample.Readings.ToDictionary(reading => reading.Id);
        var next = await service.ReadTemperaturesAsync(Ct);
        Assert.Multiple(() =>
        {
            Assert.That(sample.SessionId, Is.EqualTo(connection.SessionId));
            Assert.That(sample.Mode, Is.EqualTo(VehicleMode.Simulator));
            Assert.That(channels["engine-coolant"].Celsius, Is.EqualTo(89.5m));
            Assert.That(channels["engine-oil"].Celsius, Is.EqualTo(96.2m));
            Assert.That(channels["intake-air"].Celsius, Is.EqualTo(-3.5m));
            Assert.That(channels["gearbox-fluid"].Celsius, Is.EqualTo(73.8m));
            Assert.That(channels["body-electronics"].Outcome, Is.EqualTo(Outcome.Unsupported));
            Assert.That(channels["gearbox-electronics"].Outcome, Is.EqualTo(Outcome.Unavailable));
            Assert.That(channels["gearbox-electronics"].Celsius, Is.Null);
            Assert.That(next.Readings.Single(row => row.Id == "gearbox-fluid").Celsius, Is.EqualTo(73.9m));
        });
    }

    [Test]
    public async Task TimeoutRetiresSocketAndNextReadReconnectsByVin()
    {
        await using var simulator = new Simulator(scenario: Scenario.Partial);
        await using var service = new VehicleDiagnostics();
        await ConnectAsync(service, simulator);
        var session = service.SessionId;
        var result = await service.ReadFaultsAsync(new FaultReadRequest(0xa1), true, Ct);
        Assert.That(result.Outcome, Is.EqualTo(Outcome.TimedOut));
        Assert.That(service.Status.Connected, Is.False);
        Assert.That((await service.ReadFaultsAsync(new FaultReadRequest(0x10), true, Ct)).Outcome, Is.EqualTo(Outcome.Available));
        Assert.That(service.SessionId, Is.Not.EqualTo(session));
    }

    [Test]
    public async Task CancelledReadClosesExchange()
    {
        await using var simulator = new Simulator(scenario: Scenario.Delayed);
        await using var service = new VehicleDiagnostics();
        await ConnectAsync(service, simulator);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        await cancel.CancelAsync();
        Assert.That(async () => await service.ReadFaultsAsync(new FaultReadRequest(0xa0), true, cancel.Token),
            Throws.InstanceOf<OperationCanceledException>());
    }

    [TestCase(Scenario.WrongAck)]
    [TestCase(Scenario.InvalidLength)]
    public async Task InvalidTransportDoesNotIdentify(Scenario scenario)
    {
        await using var simulator = new Simulator(scenario: scenario);
        await using var service = new VehicleDiagnostics();
        Assert.That(async () => await ConnectAsync(service, simulator), Throws.Exception);
        Assert.That(service.Status.Connected, Is.False);
    }

    [Test]
    public async Task ModeAndVinAreValidatedBeforeUsingTheConnection()
    {
        await using var simulator = new Simulator();
        await using var service = new VehicleDiagnostics();
        Assert.That(async () => await service.ConnectAsync(
            new ConnectRequest(VehicleMode.Simulator, "127.0.0.1", Port: simulator.TcpPort, ExpectedVin: "ZZZ00000000000002"),
            new Settings(), Ct), Throws.TypeOf<OperationRejectedException>());
        Assert.That(async () => await service.ConnectAsync(
            new ConnectRequest(VehicleMode.Live, "127.0.0.1"), new Settings(), Ct), Throws.TypeOf<OperationRejectedException>());
    }

    private static Task<ConnectionStatus> ConnectAsync(VehicleDiagnostics service, Simulator simulator) =>
        service.ConnectAsync(new ConnectRequest(VehicleMode.Simulator, "127.0.0.1", Port: simulator.TcpPort,
            ExpectedVin: Simulator.Vin), new Settings(P2Milliseconds: 350), Ct);
}
