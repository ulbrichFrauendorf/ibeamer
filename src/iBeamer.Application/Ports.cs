using System.Text.Json;
using System.Text.Json.Serialization;
using iBeamer.Contracts;

namespace iBeamer.Application;

public static class WireJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };
}

public interface ILocalStore
{
    string Location { get; }
    Task<Settings> GetSettingsAsync(CancellationToken ct);
    Task<Settings> SaveSettingsAsync(Settings settings, CancellationToken ct);
    Task AddAsync(StoredRecord record, CancellationToken ct);
    Task UpdateAuditAsync(StoredRecord record, CancellationToken ct, StoredRecord? verification = null);
    Task<StoredRecord?> FindAsync(Guid id, CancellationToken ct);
    Task<HistoryPage> ListAsync(HistoryPageRequest request, CancellationToken ct);
    Task<bool> DeleteAsync(Guid id, CancellationToken ct);
    Task<CataloguePage> ListDefinitionsAsync(CataloguePageRequest request, CancellationToken ct);
    Task<CodingDefinition?> FindDefinitionAsync(string cafd, string version, string variant, VehicleMode mode, CancellationToken ct);
    Task ImportDefinitionAsync(CodingDefinition definition, CancellationToken ct);
}

public interface IVehicleDiagnostics : IAsyncDisposable
{
    Guid SessionId { get; }
    ConnectionStatus Status { get; }
    Adapter[] GetAdapters();
    Task<DiscoveredVehicle[]> DiscoverAsync(DiscoverRequest request, CancellationToken ct);
    Task<ConnectionStatus> ConnectAsync(ConnectRequest request, Settings settings, CancellationToken ct);
    Task<ConnectionStatus> DisconnectAsync();
    Task<VehicleInfo> IdentifyAsync(CancellationToken ct);
    Task<TemperatureSnapshot> ReadTemperaturesAsync(CancellationToken ct);
    EcuTarget[] Targets();
    Task<EcuInfo> IdentifyEcuAsync(byte address, CancellationToken ct);
    Capabilities GetCapabilities(byte address);
    Task<EcuScanResult> ReadFaultsAsync(FaultReadRequest request, bool reconnect, CancellationToken ct);
    Task<FaultDetails> ReadDetailsAsync(FaultDetailRequest request, CancellationToken ct);
    Task VerifySimulatorClearSafetyAsync(CancellationToken ct);
    Task SendApprovedClearAsync(byte address, CancellationToken ct);
    Task<FeatureResult<VehicleOrder>> ReadOrderAsync(CancellationToken ct);
    Task<FeatureResult<IntegrationLevels>> ReadIntegrationAsync(CancellationToken ct);
    Task<FeatureResult<CodingSnapshot>> ReadCodingAsync(byte address, CancellationToken ct);
}

public interface INotifications
{
    Task PublishAsync(string method, object value, CancellationToken ct);
}

public sealed class OperationRejectedException(string message) : InvalidOperationException(message);
