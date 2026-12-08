using System.Text;
using System.Text.Json;
using iBeamer.Application;
using iBeamer.Coding;
using iBeamer.Contracts;

namespace iBeamer.Host;

internal sealed class Operations
{
    private readonly Dictionary<string, Func<JsonElement, CancellationToken, Task<object?>>> handlers = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim stateLock = new(1);
    private readonly ILocalStore store;

    public Operations(IVehicleDiagnostics vehicle, DiagnosticOperations diagnostics, ILocalStore store)
    {
        this.store = store;
        Register("application.getVersion", () => new VersionInfo("iBeamer", "0.1.0", 3, store.Location));
        Register("application.getSettings", store.GetSettingsAsync);
        Register<Settings, Settings>("application.updateSettings", store.SaveSettingsAsync);
        Register("connection.getAdapters", vehicle.GetAdapters);
        Register("connection.getStatus", () => vehicle.Status);
        Register<DiscoverRequest, DiscoveredVehicle[]>("connection.discover", vehicle.DiscoverAsync);
        Register<ConnectRequest, ConnectionStatus>("connection.connect", diagnostics.ConnectAsync);
        Register("connection.disconnect", diagnostics.DisconnectAsync);
        Register("vehicle.identify", vehicle.IdentifyAsync);
        Register("vehicle.readTemperatures", ct => RunWithConnectionStatus(() => vehicle.ReadTemperaturesAsync(ct)));
        Register("vehicle.readOrder", diagnostics.ReadOrderAsync);
        Register("vehicle.readIntegrationLevel", diagnostics.ReadIntegrationAsync);
        Register("ecu.scan", ct => RunWithConnectionStatus(() => diagnostics.InventoryAsync(ct)));
        Register("ecu.list", diagnostics.List);
        Register<EcuAddress, EcuInfo>("ecu.identify", (request, ct) => RunWithConnectionStatus(() => vehicle.IdentifyEcuAsync(request.Address, ct)));
        Register<EcuAddress, Capabilities>("ecu.getCapabilities", (request, _) => Task.FromResult(vehicle.GetCapabilities(request.Address)));
        Register("diagnostics.readAll", diagnostics.ScanAsync);
        Register<FaultReadRequest, EcuScanResult>("diagnostics.read", (request, ct) => vehicle.ReadFaultsAsync(request, true, ct));
        Register<FaultDetailRequest, FaultDetails>("diagnostics.readDetails", vehicle.ReadDetailsAsync);
        Register<ClearScope, ClearPreparation>("diagnostics.previewClear", diagnostics.PreviewClearAsync);
        Register<ClearRequest, ClearAudit>("diagnostics.clear", diagnostics.ClearAsync);
        Register<EcuAddress, FeatureResult<CodingSnapshot>>("coding.read", ReadCodingAsync);
        Register<IdRequest, CodingDecode>("coding.decode", async (request, ct) => await DecodeAsync(await GetCodingAsync(request.Id, ct), ct));
        Register<CompareRequest, CodingComparison>("coding.compare", CompareAsync);
        Register<ExportRequest, ExportData>("coding.export", ExportCodingAsync);
        Register<HistoryPageRequest, HistoryPage>("history.list", store.ListAsync);
        Register<IdRequest, StoredRecord>("history.get", (request, ct) => GetRecordAsync(request.Id, ct));
        Register<ExportRequest, ExportData>("history.export", ExportHistoryAsync);
        Register<IdRequest, bool>("history.delete", (request, ct) => store.DeleteAsync(request.Id, ct));
        Register<CataloguePageRequest, CataloguePage>("catalogue.list", store.ListDefinitionsAsync);
        Register<DefinitionKey, CodingDefinition>("catalogue.get", async (key, ct) =>
            await store.FindDefinitionAsync(key.Cafd, key.Version, key.Variant, key.Mode, ct) ??
            throw new OperationRejectedException("The requested definition does not exist."));
        Register<ImportRequest, string[]>("catalogue.validate", (request, _) => Task.FromResult(ValidateDefinition(request)));
        Register<ImportRequest, CodingDefinition>("catalogue.import", ImportAsync);
        Register<CataloguePageRequest, CataloguePage>("catalogue.getCoverage", store.ListDefinitionsAsync);

        async Task<T> RunWithConnectionStatus<T>(Func<Task<T>> action)
        {
            var before = vehicle.Status;
            try { return await action(); }
            finally
            {
                if (before != vehicle.Status)
                    await diagnostics.PublishConnectionStatusAsync();
            }
        }

        async Task<FeatureResult<CodingSnapshot>> ReadCodingAsync(EcuAddress request, CancellationToken ct)
        {
            var result = await vehicle.ReadCodingAsync(request.Address, ct);
            if (result.Value is { } value)
                await store.AddAsync(DiagnosticOperations.Record(value.Id, "coding", value.Timestamp, value.Vehicle, true, null, value), ct);
            return result;
        }
    }

    public async Task<object?> DispatchAsync(string method, JsonElement parameters, CancellationToken ct)
    {
        if (!handlers.TryGetValue(method, out var handler))
            throw new RpcException(-32601, "Unknown operation.");
        await stateLock.WaitAsync(ct);
        try { return await handler(parameters, ct); }
        finally { stateLock.Release(); }
    }

    private void Register<T>(string method, Func<T> query) =>
        Register(method, _ => Task.FromResult(query()));

    private void Register<T>(string method, Func<CancellationToken, Task<T>> query) =>
        handlers.Add(method, async (parameters, ct) =>
        {
            if (parameters.EnumerateObject().Any())
                throw new RpcException(-32602, "Operation takes no parameters.");
            return await query(ct);
        });

    private void Register<TRequest, TResult>(string method, Func<TRequest, CancellationToken, Task<TResult>> handler) =>
        handlers.Add(method, async (parameters, ct) =>
        {
            RequireParameters<TRequest>(parameters);
            var request = parameters.Deserialize<TRequest>(WireJson.Options);
            if (request is null)
                throw new RpcException(-32602, "Missing operation parameters.");
            return await handler(request, ct);
        });

    private static void RequireParameters<T>(JsonElement parameters)
    {
        string[] required = typeof(T) switch
        {
            var type when type == typeof(DiscoverRequest) => ["mode"],
            var type when type == typeof(ConnectRequest) => ["mode", "address"],
            var type when type == typeof(EcuAddress) || type == typeof(FaultReadRequest) => ["address"],
            var type when type == typeof(FaultDetailRequest) => ["address", "code", "record", "kind"],
            var type when type == typeof(ClearRequest) => ["token", "confirmed"],
            var type when type == typeof(CompareRequest) => ["before", "after"],
            var type when type == typeof(ExportRequest) => ["id", "format"],
            var type when type == typeof(IdRequest) => ["id"],
            var type when type == typeof(ImportRequest) => ["json"],
            var type when type == typeof(DefinitionKey) => ["cafd", "version", "variant", "mode"],
            _ => []
        };
        if (required.Any(key => !parameters.TryGetProperty(key, out var value) || value.ValueKind == JsonValueKind.Null))
            throw new RpcException(-32602, "Required operation parameters are missing.");
    }

    private async Task<StoredRecord> GetRecordAsync(Guid id, CancellationToken ct) =>
        await store.FindAsync(id, ct) ?? throw new OperationRejectedException("The requested local snapshot does not exist.");

    private async Task<CodingSnapshot> GetCodingAsync(Guid id, CancellationToken ct)
    {
        var record = await GetRecordAsync(id, ct);
        if (record.Kind != "coding")
            throw new OperationRejectedException("Select a coding snapshot.");
        return record.Data.Deserialize<CodingSnapshot>(WireJson.Options) ?? throw new InvalidDataException("Invalid coding snapshot.");
    }

    private async Task<CodingDecode> DecodeAsync(CodingSnapshot snapshot, CancellationToken ct) =>
        CodingDecoder.Decode(snapshot,
            await store.FindDefinitionAsync(snapshot.Cafd, snapshot.Version, snapshot.Variant, snapshot.Vehicle.Mode, ct));

    private async Task<CodingComparison> CompareAsync(CompareRequest request, CancellationToken ct)
    {
        var before = await GetCodingAsync(request.Before, ct);
        var after = await GetCodingAsync(request.After, ct);
        if (before.Vehicle.Vin != after.Vehicle.Vin || before.Vehicle.Mode != after.Vehicle.Mode || before.Ecu.Address != after.Ecu.Address)
            throw new OperationRejectedException("Compare snapshots from the same vehicle, mode and ECU.");
        return CodingDecoder.Compare(before, after, await DecodeAsync(before, ct), await DecodeAsync(after, ct));
    }

    private async Task<CodingDefinition> ImportAsync(ImportRequest request, CancellationToken ct)
    {
        var definition = GetDefinition(request);
        var errors = CodingDecoder.Validate(definition);
        if (errors.Length > 0)
            throw new OperationRejectedException(errors[0]);
        await store.ImportDefinitionAsync(definition, ct);
        return definition;
    }

    private static string[] ValidateDefinition(ImportRequest request)
    {
        try { return CodingDecoder.Validate(GetDefinition(request)); }
        catch (OperationRejectedException error) { return [error.Message]; }
    }

    private static CodingDefinition GetDefinition(ImportRequest request)
    {
        try { return CodingDefinitionJson.Parse(request.Json, WireJson.Options); }
        catch (JsonException error) { throw new OperationRejectedException(error.Message); }
    }
    private async Task<ExportData> ExportCodingAsync(ExportRequest request, CancellationToken ct)
    {
        var snapshot = await GetCodingAsync(request.Id, ct);
        var name = $"coding-{snapshot.Vehicle.Mode.ToString().ToLowerInvariant()}-{snapshot.Id:D}";
        if (request.Format == "raw")
            return Export(name, "bin", "application/octet-stream", Convert.FromHexString(snapshot.RawHex));
        var decoded = await DecodeAsync(snapshot, ct);
        return request.Format switch
        {
            "json" => Export(name, "json", "application/json", JsonSerializer.SerializeToUtf8Bytes(new { snapshot, decoded }, WireJson.Options)),
            "csv" => Csv(name,
                ["mode", "cafd", "version", "id", "group", "name", "raw", "value", "outcome", "source"],
                decoded.Parameters.Select(row => new[] { snapshot.Vehicle.Mode.ToString(), snapshot.Cafd, snapshot.Version,
                    row.Id, row.Group, row.Name, row.RawHex, row.Value, row.Outcome.ToString(), decoded.Source })),
            _ => throw new OperationRejectedException("Choose JSON, CSV or raw coding export.")
        };
    }

    private async Task<ExportData> ExportHistoryAsync(ExportRequest request, CancellationToken ct)
    {
        var entry = await GetRecordAsync(request.Id, ct);
        var name = $"{entry.Kind}-{entry.Vehicle.Mode.ToString().ToLowerInvariant()}-{entry.Id:D}";
        if (request.Format == "json")
            return Export(name, "json", "application/json", JsonSerializer.SerializeToUtf8Bytes(entry, WireJson.Options));
        if (request.Format != "csv" || entry.Kind != "scan")
            throw new OperationRejectedException("CSV history export is available for diagnostic scans.");
        var scan = entry.Data.Deserialize<Scan>(WireJson.Options) ?? throw new InvalidDataException("Invalid scan.");
        var rows = scan.Results.SelectMany(result => result.Faults.Length == 0
            ? [new string?[] { scan.Vehicle.Mode.ToString(), scan.Timestamp.ToString("O"), scan.Purpose.ToString(), result.Target.Name,
                result.Outcome.ToString(), null, null, null, result.Error }]
            : result.Faults.Select(fault => new[] { scan.Vehicle.Mode.ToString(), scan.Timestamp.ToString("O"), scan.Purpose.ToString(), result.Target.Name,
                result.Outcome.ToString(), fault.Code, fault.Status.ToString("X2"), fault.Description, result.Error }));
        return Csv(name, ["mode", "timestamp", "purpose", "ecu", "outcome", "code", "status", "description", "error"], rows);
    }

    private static ExportData Csv(string name, string[] headers, IEnumerable<string?[]> rows)
    {
        var result = new StringBuilder().AppendLine(string.Join(',', headers));
        foreach (var row in rows)
            result.AppendLine(string.Join(',', row.Select(CsvCell)));
        return Export(name, "csv", "text/csv", Encoding.UTF8.GetBytes(result.ToString()));
    }

    private static string CsvCell(string? input)
    {
        var value = input ?? "";
        if (value.TrimStart() is ['=' or '+' or '-' or '@', ..] || value.StartsWith('\t') || value.StartsWith('\r'))
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }

    private static ExportData Export(string name, string extension, string type, byte[] bytes) =>
        new($"{name}.{extension}", type, Convert.ToBase64String(bytes));
}

internal sealed class RpcException(int code, string message) : Exception(message)
{
    public int Code { get; } = code;
}
