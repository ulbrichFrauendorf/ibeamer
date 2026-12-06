using System.Text.Json;
using Invensys.Bmw.Contracts;

namespace Invensys.Bmw.Application;

public sealed class DiagnosticOperations(IVehicleDiagnostics vehicle, ILocalStore store, INotifications notifications)
{
    private static readonly TimeSpan PreviewLifetime = TimeSpan.FromMinutes(2);
    private sealed record Authorization(ClearPreparation Preview, Guid Session, Scan Original);
    private Authorization? pending;
    private EcuInfo[] inventory = [];

    public async Task<ConnectionStatus> ConnectAsync(ConnectRequest request, CancellationToken ct)
    {
        InvalidateSession();
        try { return await vehicle.ConnectAsync(request, await store.GetSettingsAsync(ct), ct); }
        finally { await notifications.PublishAsync("connection.changed", vehicle.Status, CancellationToken.None); }
    }

    public async Task<ConnectionStatus> DisconnectAsync(CancellationToken ct)
    {
        InvalidateSession();
        var status = await vehicle.DisconnectAsync();
        await notifications.PublishAsync("connection.changed", status, ct);
        return status;
    }

    public EcuInfo[] List() => inventory.Length > 0 ? inventory :
        vehicle.Status.Connected
            ? vehicle.Targets().Select(target => new EcuInfo(target, Outcome.Unavailable, Error: "Identification has not been read.")).ToArray()
            : [];

    public Task PublishConnectionStatusAsync() => notifications.PublishAsync("connection.changed", vehicle.Status, CancellationToken.None);

    public async Task<EcuInfo[]> InventoryAsync(CancellationToken ct)
    {
        await vehicle.IdentifyAsync(ct);
        List<EcuInfo> modules = [];
        foreach (var target in vehicle.Targets())
            modules.Add(await vehicle.IdentifyEcuAsync(target.Address, ct));
        inventory = modules.ToArray();
        return inventory;
    }

    public async Task<Scan> ScanAsync(CancellationToken ct)
    {
        var identity = await vehicle.IdentifyAsync(ct);
        var scan = await ReadTargetsAsync(identity, vehicle.Targets(), ScanPurpose.FullVehicle, ct);
        await store.AddAsync(ScanRecord(scan), ct);
        await notifications.PublishAsync("diagnostics.completed", scan, ct);
        return scan;
    }

    private async Task<Scan> ReadTargetsAsync(VehicleInfo identity, EcuTarget[] targets, ScanPurpose purpose, CancellationToken ct)
    {
        var timestamp = DateTimeOffset.UtcNow;
        List<EcuScanResult> results = [];
        foreach (var target in targets)
        {
            results.Add(await vehicle.ReadFaultsAsync(new FaultReadRequest(target.Address), purpose == ScanPurpose.FullVehicle, ct));
            await notifications.PublishAsync("diagnostics.progress", new ScanProgress(results.Count, targets.Length, target), ct);
        }
        var scopeComplete = targets.Length > 0 && results.All(row => row.Outcome == Outcome.Available);
        return new Scan(Guid.NewGuid(), timestamp, identity,
            purpose == ScanPurpose.FullVehicle && identity.Mode == VehicleMode.Simulator && scopeComplete,
            results.ToArray(), purpose, targets.Select(target => (int)target.Address).Order().ToArray(), scopeComplete);
    }

    public async Task<ClearPreparation> PreviewClearAsync(ClearScope scope, CancellationToken ct)
    {
        pending = null;
        await vehicle.VerifySimulatorClearSafetyAsync(ct);
        var identity = await vehicle.IdentifyAsync(ct);
        var targets = vehicle.Targets().Where(target => (!scope.Address.HasValue || target.Address == scope.Address) &&
            vehicle.GetCapabilities(target.Address).ClearFaults).ToArray();
        if (targets.Length == 0)
            throw new OperationRejectedException("The requested scope contains no supported fault-clear targets.");
        var original = await ReadTargetsAsync(identity, targets, ScanPurpose.ClearPreview, ct);
        await store.AddAsync(ScanRecord(original), ct);
        if (!original.ScopeComplete)
            throw new OperationRejectedException("Original fault memory could not be read for every requested ECU.");
        var preview = new ClearPreparation(Guid.NewGuid(), DateTimeOffset.UtcNow.Add(PreviewLifetime), original.Id,
            identity.Vin, targets,
            "This clears the selected ECU fault groups. It does not repair underlying problems. Freeze-frame and emissions readiness information may be lost.");
        pending = new Authorization(preview, vehicle.SessionId, original);
        return preview;
    }

    public async Task<ClearAudit> ClearAsync(ClearRequest request, CancellationToken ct)
    {
        if (!request.Confirmed || pending is not { } approved || request.Token != approved.Preview.Token)
            throw new OperationRejectedException("An explicit confirmation for the current clear preview is required.");
        pending = null;
        if (approved.Session != vehicle.SessionId || approved.Preview.Expires <= DateTimeOffset.UtcNow || !vehicle.Status.Connected)
            throw new OperationRejectedException("The connection or clear preview has expired.");

        await vehicle.VerifySimulatorClearSafetyAsync(ct);
        var identity = await vehicle.IdentifyAsync(ct);
        if (identity.Vin != approved.Preview.Vin)
            throw new OperationRejectedException("Vehicle identity changed after the preview.");

        if (await store.FindAsync(approved.Original.Id, ct) is null)
            throw new OperationRejectedException("The confirmation snapshot was deleted. Review a new clear preview.");
        var current = await ReadTargetsAsync(identity, approved.Preview.Targets, ScanPurpose.ClearRecheck, ct);
        await store.AddAsync(ScanRecord(current), ct);
        if (!current.ScopeComplete || !FaultMemoryMatches(approved.Original, current))
            throw new OperationRejectedException("Fault memory changed after the preview. Review a new clear preview.");

        var targets = approved.Preview.Targets;
        var results = targets.Select(target => new ClearResult(target, ClearDisposition.NotAttempted, [], [], [], null)).ToArray();
        var audit = new ClearAudit(Guid.NewGuid(), DateTimeOffset.UtcNow, identity, approved.Original.Id, null, false, results, current.Id);
        await store.AddAsync(AuditRecord(audit), ct);
        Scan? verification = null;
        var getAfter = false;
        try
        {
            for (var index = 0; index < targets.Length; index++)
            {
                ct.ThrowIfCancellationRequested();
                await vehicle.VerifySimulatorClearSafetyAsync(ct);
                var target = targets[index];
                results[index] = results[index] with { Status = ClearDisposition.Indeterminate, Detail = "Dispatch started." };
                await store.UpdateAuditAsync(AuditRecord(audit), CancellationToken.None);
                try
                {
                    await vehicle.SendApprovedClearAsync(target.Address, ct);
                    getAfter = true;
                    var readback = await vehicle.ReadFaultsAsync(new FaultReadRequest(target.Address), reconnect: false, ct);
                    results[index] = results[index] with { ImmediateReadback = readback };
                    if (readback.Outcome != Outcome.Available)
                    {
                        results[index] = results[index] with { Detail = "ECU acknowledged clear. Immediate readback could not confirm its result." };
                        break;
                    }
                    results[index] = results[index] with { Detail = "ECU acknowledged clear. Final verification is pending." };
                }
                catch (OperationRejectedException error)
                {
                    results[index] = results[index] with { Status = ClearDisposition.Rejected, Detail = error.Message };
                }
                catch (Exception error) when (error is IOException or InvalidDataException or TimeoutException)
                {
                    results[index] = results[index] with { Detail = "Connection or response failed after dispatch. Outcome is unknown." };
                    break;
                }
                await store.UpdateAuditAsync(AuditRecord(audit), CancellationToken.None);
            }

            if (getAfter && vehicle.Status.Connected)
            {
                var after = await ReadTargetsAsync(identity, targets, ScanPurpose.ClearVerification, ct);
                verification = after;
                for (var index = 0; index < targets.Length; index++)
                {
                    if (results[index].ImmediateReadback is not { Outcome: Outcome.Available } immediate)
                        continue;
                    var row = after.Results[index];
                    if (row.Outcome != Outcome.Available)
                    {
                        results[index] = results[index] with { Detail = $"Final verification failed ({row.Outcome})." };
                        continue;
                    }
                    var before = current.Results[index].Faults.Select(fault => fault.Code).ToHashSet();
                    var remaining = row.Faults.Select(fault => fault.Code).ToHashSet();
                    var returning = before.Except(immediate.Faults.Select(fault => fault.Code)).Intersect(remaining).Order().ToArray();
                    results[index] = results[index] with
                    {
                        Status = returning.Length > 0 ? ClearDisposition.Returning :
                            remaining.Count > 0 ? ClearDisposition.Remaining : ClearDisposition.Cleared,
                        Cleared = before.Except(remaining).Order().ToArray(),
                        Remaining = remaining.Except(returning).Order().ToArray(),
                        Returning = returning,
                        Detail = remaining.Except(before).Any() ? "Final verification found new codes." : null
                    };
                }
            }
            audit = audit with { AfterScanId = verification?.Id,
                Completed = results.All(result => result.Status is not (ClearDisposition.Indeterminate or ClearDisposition.NotAttempted)) };
            return audit;
        }
        finally
        {
            if (verification is null)
                for (var index = 0; index < results.Length; index++)
                    if (results[index].ImmediateReadback?.Outcome == Outcome.Available)
                        results[index] = results[index] with { Detail = "Final verification did not complete." };
            await store.UpdateAuditAsync(AuditRecord(audit), CancellationToken.None,
                verification is null ? null : ScanRecord(verification));
            await notifications.PublishAsync("connection.changed", vehicle.Status, CancellationToken.None);
        }
    }

    public async Task<FeatureResult<VehicleOrder>> ReadOrderAsync(CancellationToken ct)
    {
        var result = await vehicle.ReadOrderAsync(ct);
        if (result.Value is { } value)
            await SaveVehicleSnapshotAsync("vehicleOrder", value, ct);
        return result;
    }

    public async Task<FeatureResult<IntegrationLevels>> ReadIntegrationAsync(CancellationToken ct)
    {
        var result = await vehicle.ReadIntegrationAsync(ct);
        if (result.Value is { } value)
            await SaveVehicleSnapshotAsync("integrationLevel", value, ct);
        return result;
    }

    private async Task SaveVehicleSnapshotAsync<T>(string kind, T value, CancellationToken ct)
    {
        var identity = vehicle.Status.Vehicle ?? throw new OperationRejectedException("Connect to a vehicle first.");
        await store.AddAsync(Record(Guid.NewGuid(), kind, DateTimeOffset.UtcNow, identity, true, null, value), ct);
    }

    private void InvalidateSession()
    {
        pending = null;
        inventory = [];
    }

    private static bool FaultMemoryMatches(Scan left, Scan right) =>
        left.Results.Length == right.Results.Length && left.Results.Zip(right.Results).All(pair => pair.First.Target.Address == pair.Second.Target.Address &&
            pair.First.Faults.OrderBy(fault => fault.Code).SequenceEqualByStatus(pair.Second.Faults));

    private static StoredRecord AuditRecord(ClearAudit value) =>
        Record(value.Id, "clear", value.Timestamp, value.Vehicle, value.Completed, null, value);

    private static StoredRecord ScanRecord(Scan value) =>
        Record(value.Id, "scan", value.Timestamp, value.Vehicle, value.Complete,
            value.Results.Sum(row => row.Faults.Length), value);

    public static StoredRecord Record<T>(Guid id, string kind, DateTimeOffset timestamp, VehicleInfo identity,
        bool complete, int? faultCount, T value) => new(id, kind, timestamp, identity, complete, faultCount,
        JsonSerializer.SerializeToElement(value, WireJson.Options));
}

internal static class FaultEquality
{
    public static bool SequenceEqualByStatus(this IEnumerable<Fault> left, IEnumerable<Fault> right) =>
        left.Select(fault => (fault.Code, fault.Status)).SequenceEqual(
            right.OrderBy(fault => fault.Code).Select(fault => (fault.Code, fault.Status)));
}
