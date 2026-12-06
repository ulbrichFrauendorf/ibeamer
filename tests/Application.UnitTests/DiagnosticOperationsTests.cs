using EcuSimulator;
using System.Text.Json;
using Invensys.Bmw.Application;
using Invensys.Bmw.Contracts;
using Invensys.Bmw.Diagnostics;
using Invensys.Bmw.Infrastructure;
using Microsoft.Data.Sqlite;
using NUnit.Framework;

namespace Application.UnitTests;

public sealed class DiagnosticOperationsTests
{
    private static CancellationToken Ct => TestContext.CurrentContext.CancellationToken;
    private DirectoryInfo directory = null!;
    private LocalStore store = null!;

    [SetUp]
    public async Task SetUp()
    {
        directory = Directory.CreateTempSubdirectory("invensys-bmw-tests-");
        store = new LocalStore(directory.FullName);
        await store.InitializeAsync(Ct);
    }

    [TearDown]
    public void TearDown()
    {
        SqliteConnection.ClearAllPools();
        directory.Delete(recursive: true);
    }

    [Test]
    public async Task ScanRecordsModuleOutcomesInSQLite()
    {
        await using var simulation = new Simulator(scenario: Scenario.Faults | Scenario.Partial);
        await using var vehicle = new VehicleDiagnostics();
        var app = await OpenAsync(vehicle, simulation);
        var scan = await app.ScanAsync(Ct);
        var entry = await store.FindAsync(scan.Id, Ct);
        Assert.Multiple(() =>
        {
            Assert.That(scan.Complete, Is.False);
            Assert.That(scan.Results, Has.Length.EqualTo(3));
            Assert.That(scan.Results.Single(row => row.Target.Address == 0xa1).Outcome, Is.EqualTo(Outcome.TimedOut));
            Assert.That(entry?.FaultCount, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task ClearRequiresConfirmationPersistsOriginalAndCannotBeReplayed()
    {
        await using var simulation = new Simulator(scenario: Scenario.Faults);
        await using var vehicle = new VehicleDiagnostics();
        var app = await OpenAsync(vehicle, simulation);
        var preview = await app.PreviewClearAsync(new ClearScope(0xa0), Ct);
        Assert.That(async () => await app.ClearAsync(new ClearRequest(preview.Token, false), Ct),
            Throws.TypeOf<OperationRejectedException>());
        var audit = await app.ClearAsync(new ClearRequest(preview.Token, true), Ct);
        var original = await store.FindAsync(preview.BeforeScanId, Ct);
        var before = await store.FindAsync(audit.RecheckScanId!.Value, Ct);
        Assert.Multiple(() =>
        {
            Assert.That(original?.FaultCount, Is.EqualTo(2));
            Assert.That(before?.FaultCount, Is.EqualTo(2));
            Assert.That(audit.BeforeScanId, Is.EqualTo(preview.BeforeScanId));
            Assert.That(audit.Results.Single().Status, Is.EqualTo(ClearDisposition.Cleared));
            Assert.That(audit.AfterScanId, Is.Not.Null);
        });
        Assert.That(async () => await app.ClearAsync(new ClearRequest(preview.Token, true), Ct),
            Throws.TypeOf<OperationRejectedException>());
        var reopened = new LocalStore(directory.FullName);
        foreach (var id in new[] { audit.BeforeScanId, audit.RecheckScanId.Value, audit.AfterScanId!.Value })
        {
            Assert.That(await reopened.FindAsync(id, Ct), Is.Not.Null);
            Assert.That(async () => await reopened.DeleteAsync(id, Ct), Throws.TypeOf<OperationRejectedException>());
        }
    }

    [Test]
    public async Task DeletedPreviewCannotDispatchClear()
    {
        await using var simulation = new Simulator();
        await using var vehicle = new VehicleDiagnostics();
        var app = await OpenAsync(vehicle, simulation);
        var preview = await app.PreviewClearAsync(new ClearScope(0xa0), Ct);
        Assert.That(await new LocalStore(directory.FullName).DeleteAsync(preview.BeforeScanId, Ct), Is.True);
        Assert.That(async () => await app.ClearAsync(new ClearRequest(preview.Token, true), Ct),
            Throws.TypeOf<OperationRejectedException>());
        Assert.That((await vehicle.ReadFaultsAsync(new FaultReadRequest(0xa0), true, Ct)).Faults, Has.Length.EqualTo(2));
    }

    [Test]
    public async Task ScopeMetadataKeepsClearReadsOutOfFullScanHistory()
    {
        await using var simulation = new Simulator();
        await using var vehicle = new VehicleDiagnostics();
        var app = await OpenAsync(vehicle, simulation);
        var initial = await app.ScanAsync(Ct);
        var abandoned = await app.PreviewClearAsync(new ClearScope(0xa0), Ct);
        var approved = await app.PreviewClearAsync(new ClearScope(0xa0), Ct);
        await app.ClearAsync(new ClearRequest(approved.Token, true), Ct);
        var final = await app.ScanAsync(Ct);
        var page = await store.ListAsync(new(Kind: "scan"), Ct);
        Assert.Multiple(() =>
        {
            var comparable = page.Items.Where(row => row.Purpose == ScanPurpose.FullVehicle && row.Complete).ToArray();
            Assert.That(comparable.Select(row => row.Id), Is.EqualTo(new[] { final.Id, initial.Id }));
            Assert.That(comparable.Select(row => row.FaultCount), Is.EqualTo(new[] { 1, 3 }));
            var scoped = page.Items.Single(row => row.Id == abandoned.BeforeScanId);
            Assert.That(scoped.Purpose, Is.EqualTo(ScanPurpose.ClearPreview));
            Assert.That(scoped.Complete, Is.False);
            Assert.That(scoped.ScopeComplete, Is.True);
        });
        Assert.That(await store.DeleteAsync(abandoned.BeforeScanId, Ct), Is.True);
    }

    [TestCase(Scenario.DisconnectOnClear, ClearDisposition.Indeterminate)]
    [TestCase(Scenario.RejectClear, ClearDisposition.Rejected)]
    public async Task AuditRetainsOriginalWhenClearIsRejectedOrInterrupted(Scenario scenario, ClearDisposition disposition)
    {
        await using var simulation = new Simulator(scenario: Scenario.Faults | scenario);
        await using var vehicle = new VehicleDiagnostics();
        var app = await OpenAsync(vehicle, simulation);
        var preview = await app.PreviewClearAsync(new ClearScope(), Ct);
        var audit = await app.ClearAsync(new ClearRequest(preview.Token, true), Ct);
        var rejected = disposition == ClearDisposition.Rejected;
        Assert.Multiple(() =>
        {
            Assert.That(audit.Completed, Is.EqualTo(rejected));
            Assert.That(audit.Results.Select(row => row.Status), Is.EqualTo(new[]
                { disposition, rejected ? ClearDisposition.Rejected : ClearDisposition.NotAttempted }));
            Assert.That(audit.AfterScanId, Is.Null);
        });
        var reopened = new LocalStore(directory.FullName);
        Assert.That((await reopened.FindAsync(audit.Id, Ct))?.Complete, Is.EqualTo(rejected));
        foreach (var id in new[] { preview.BeforeScanId, audit.RecheckScanId!.Value })
        {
            Assert.That(await reopened.FindAsync(id, Ct), Is.Not.Null);
            Assert.That(async () => await reopened.DeleteAsync(id, Ct), Throws.TypeOf<OperationRejectedException>());
        }
        var engine = await vehicle.ReadFaultsAsync(new FaultReadRequest(0xa1), true, Ct);
        Assert.That(engine.Faults, Has.Length.EqualTo(1));
    }

    [Test]
    public async Task ReportsFaultThatReturnsAfterCleanReadback()
    {
        await using var simulation = new Simulator(scenario: Scenario.Faults | Scenario.ReturningFaults);
        await using var vehicle = new VehicleDiagnostics();
        var app = await OpenAsync(vehicle, simulation);
        var preview = await app.PreviewClearAsync(new ClearScope(0xa0), Ct);
        var audit = await app.ClearAsync(new ClearRequest(preview.Token, true), Ct);
        Assert.That(audit.Results.Single().Status, Is.EqualTo(ClearDisposition.Returning));
        Assert.That(audit.Results.Single().Returning, Is.EqualTo(new[] { "AA1001" }));
    }

    [TestCase(Scenario.VerificationTimeout, ClearDisposition.Indeterminate, false)]
    [TestCase(Scenario.NewFaultAfterClear, ClearDisposition.Remaining, true)]
    public async Task PersistsFinalOutcomeSeparatelyFromCleanImmediateRead(Scenario scenario, ClearDisposition expected, bool complete)
    {
        await using var simulation = new Simulator(scenario: Scenario.Faults | scenario);
        var dispatches = 0;
        await using var vehicle = new VehicleDiagnostics(captureSimulator: (outgoing, frame) =>
        {
            if (outgoing && frame.Control == Invensys.Bmw.Protocol.Hsfz.Control.Diagnostic &&
                frame.Body is [_, _, 0x14, ..])
                Interlocked.Increment(ref dispatches);
        });
        var app = await OpenAsync(vehicle, simulation);
        var preview = await app.PreviewClearAsync(new(0xa0), Ct);
        var result = await app.ClearAsync(new(preview.Token, true), Ct);
        var reopened = new LocalStore(directory.FullName);
        var audit = (await reopened.FindAsync(result.Id, Ct))!.Data.Deserialize<ClearAudit>(WireJson.Options)!;
        var row = audit.Results.Single();
        Assert.Multiple(() =>
        {
            Assert.That(dispatches, Is.EqualTo(1));
            Assert.That(row.ImmediateReadback?.Outcome, Is.EqualTo(Outcome.Available));
            Assert.That(row.ImmediateReadback?.Faults, Is.Empty);
            Assert.That(audit.AfterScanId, Is.Not.Null);
            Assert.That(audit.Completed, Is.EqualTo(complete));
            Assert.That(row.Status, Is.EqualTo(expected));
            Assert.That(row.Remaining, Is.EqualTo(complete ? new[] { "CC3001" } : Array.Empty<string>()));
        });
    }

    [TestCase(Scenario.IdentificationTimeout, Outcome.TimedOut, false)]
    [TestCase(Scenario.UnsupportedHardwareId, Outcome.Available, true)]
    public async Task IdentificationPreservesVerifiedFieldsAndStopsOnTransportFailure(Scenario scenario, Outcome expected, bool softwareRead)
    {
        await using var simulation = new Simulator(scenario: scenario);
        var softwareRequests = 0;
        await using var vehicle = new VehicleDiagnostics(captureSimulator: (outgoing, frame) =>
        {
            if (outgoing && frame.Control == Invensys.Bmw.Protocol.Hsfz.Control.Diagnostic &&
                frame.Body is [_, 0xa0, 0x22, 0xf1, 0x88])
                Interlocked.Increment(ref softwareRequests);
        });
        await OpenAsync(vehicle, simulation);
        var ecu = await vehicle.IdentifyEcuAsync(0xa0, Ct);
        Assert.Multiple(() =>
        {
            Assert.That(ecu.Vin, Is.EqualTo(Simulator.Vin));
            Assert.That(ecu.Hardware, Is.Null);
            Assert.That(ecu.Outcome, Is.EqualTo(expected));
            Assert.That(softwareRequests, Is.EqualTo(softwareRead ? 1 : 0));
            Assert.That(vehicle.Status.Connected, Is.EqualTo(softwareRead));
        });
    }

    [Test]
    public async Task HistoryCursorVisitsTiedRowsAndFindsCodingBeforeNewerScans()
    {
        var vehicle = new VehicleInfo(Simulator.Vin, VehicleMode.Simulator, null, null, "127.0.0.1", 16, "HSFZ");
        var timestamp = DateTimeOffset.UtcNow;
        var codingId = Guid.NewGuid();
        await store.AddAsync(DiagnosticOperations.Record(codingId, "coding", timestamp.AddDays(-1), vehicle, true, null, new { }), Ct);
        for (var index = 0; index < 501; index++)
        {
            var id = Guid.NewGuid();
            await store.AddAsync(DiagnosticOperations.Record(id, "scan", timestamp, vehicle, true, 0,
                new { id, timestamp, vehicle, complete = true, results = Array.Empty<EcuScanResult>() }), Ct);
        }
        var ids = new HashSet<Guid>();
        HistoryCursor? after = null;
        do
        {
            var page = await store.ListAsync(new(After: after), Ct);
            foreach (var row in page.Items)
            {
                Assert.That(ids.Add(row.Id), Is.True);
                if (row.Kind == "scan")
                    Assert.That(row.Purpose == ScanPurpose.Unknown && !row.Complete, Is.True);
            }
            after = page.Next;
        } while (after is not null && ids.Count <= 502);
        Assert.That(ids, Has.Count.EqualTo(502));
        Assert.That((await store.ListAsync(new(Kind: "coding"), Ct)).Items.Single().Id, Is.EqualTo(codingId));
    }

    [TestCase(Scenario.Unsafe)]
    [TestCase(Scenario.IgnitionOff)]
    [TestCase(Scenario.LowVoltage)]
    public async Task SafetyConditionsRejectClearPreview(Scenario scenario)
    {
        await using var simulation = new Simulator(scenario: scenario);
        await using var vehicle = new VehicleDiagnostics();
        var app = await OpenAsync(vehicle, simulation);
        Assert.That(async () => await app.PreviewClearAsync(new ClearScope(), Ct), Throws.TypeOf<OperationRejectedException>());
        Assert.That((await store.ListAsync(new(), Ct)).Items, Is.Empty);
    }

    [Test]
    public async Task DisconnectInvalidatesExistingClearToken()
    {
        await using var simulation = new Simulator(scenario: Scenario.Faults);
        await using var vehicle = new VehicleDiagnostics();
        var app = await OpenAsync(vehicle, simulation);
        var preview = await app.PreviewClearAsync(new ClearScope(), Ct);
        await app.DisconnectAsync(Ct);
        Assert.That(async () => await app.ClearAsync(new ClearRequest(preview.Token, true), Ct),
            Throws.TypeOf<OperationRejectedException>());
    }

    private async Task<DiagnosticOperations> OpenAsync(VehicleDiagnostics vehicle, Simulator simulator)
    {
        var app = new DiagnosticOperations(vehicle, store, new NoNotifications());
        await app.ConnectAsync(new ConnectRequest(VehicleMode.Simulator, "127.0.0.1", Port: simulator.TcpPort), Ct);
        return app;
    }

    private sealed class NoNotifications : INotifications
    {
        public Task PublishAsync(string method, object value, CancellationToken ct) => Task.CompletedTask;
    }
}
