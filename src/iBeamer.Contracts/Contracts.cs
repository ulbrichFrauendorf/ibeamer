namespace iBeamer.Contracts;

public static class WireLimits
{
    public const int MaxFrameBytes = 1024 * 1024;
}

public enum VehicleMode { Live, Simulator }
public enum Outcome { Available, Unsupported, Unavailable, TimedOut, Rejected, Invalid }
public enum ClearDisposition { Cleared, Remaining, Returning, Rejected, Indeterminate, NotAttempted }
public enum ScanPurpose { Unknown, FullVehicle, ClearPreview, ClearRecheck, ClearVerification }

public sealed record VersionInfo(string Product, string Version, int ProtocolVersion, string StoragePath);
public sealed record Adapter(string Id, string Name, string Address);
public sealed record DiscoverRequest(VehicleMode Mode, string? AdapterId = null, int? Port = null);
public sealed record ConnectRequest(VehicleMode Mode, string Address, string? AdapterId = null, int? Port = null,
    string? ExpectedVin = null, string? Platform = null);
public sealed record DiscoveredVehicle(string Address, string Vin, byte Gateway, VehicleMode Mode, string AdapterId);
public sealed record VehicleInfo(string Vin, VehicleMode Mode, string? Chassis, string? Model, string Address, byte Gateway,
    string Protocol, bool? IgnitionOn = null, decimal? Voltage = null, string? SelectedPlatform = null);
public sealed record ConnectionStatus(bool Connected, VehicleInfo? Vehicle, Guid SessionId = default);
public sealed record TemperatureReading(string Id, string Name, string ControlUnit, decimal? Celsius, Outcome Outcome, string? Detail = null);
public sealed record TemperatureSnapshot(Guid SessionId, DateTimeOffset Timestamp, VehicleMode Mode,
    TemperatureReading[] Readings, string? CoverageNote);
public sealed record EcuTarget(byte Address, string Name, string Description);
public sealed record EcuAddress(byte Address);
public sealed record EcuInfo(EcuTarget Target, Outcome Outcome, string? Vin = null, string? Hardware = null,
    string? Software = null, string? Cafd = null, string? Error = null, string? SparePart = null,
    string? SerialNumber = null, string? BootSoftware = null, string? SoftwareVersion = null);
public sealed record Capabilities(bool ReadFaults, bool ReadDetails, bool ClearFaults, bool ReadCoding, string? Limitation);
public sealed record Fault(string Code, byte Status, string[] Flags, string? Description, string? Severity, string? ReferenceVersion);
public sealed record FaultReadRequest(byte Address, byte StatusMask = 255);
public sealed record FaultDetailRequest(byte Address, string Code, byte Record, string Kind);
public sealed record FaultDetails(Outcome Outcome, string? RawHex, string? Limitation);
public sealed record EcuScanResult(EcuTarget Target, Outcome Outcome, byte? AvailabilityMask, Fault[] Faults, string? Error,
    bool CanClearFaults = false);
public sealed record Scan(Guid Id, DateTimeOffset Timestamp, VehicleInfo Vehicle, bool Complete, EcuScanResult[] Results,
    ScanPurpose Purpose = ScanPurpose.Unknown, int[]? RequestedAddresses = null, bool ScopeComplete = false);
public sealed record ScanProgress(int Completed, int Total, EcuTarget Target);
public sealed record ClearScope(byte? Address = null);
public sealed record ClearRequest(Guid Token, bool Confirmed);
public sealed record ClearPreparation(Guid Token, DateTimeOffset Expires, Guid BeforeScanId, string Vin,
    EcuTarget[] Targets, string Warning);
public sealed record ClearResult(EcuTarget Target, ClearDisposition Status, string[] Cleared, string[] Remaining,
    string[] Returning, string? Detail, EcuScanResult? ImmediateReadback = null);
public sealed record ClearAudit(Guid Id, DateTimeOffset Timestamp, VehicleInfo Vehicle, Guid BeforeScanId,
    Guid? AfterScanId, bool Completed, ClearResult[] Results, Guid? RecheckScanId = null);
public sealed record IdRequest(Guid Id);
public sealed record ExportRequest(Guid Id, string Format);
public sealed record ExportData(string FileName, string MediaType, string Base64);
public sealed record HistorySummary(Guid Id, string Kind, DateTimeOffset Timestamp, string Vin, VehicleMode Mode,
    bool Complete, int? FaultCount, ScanPurpose? Purpose = null, string? TargetSet = null, bool ScopeComplete = false);
public sealed record HistoryCursor(DateTimeOffset Timestamp, Guid Id);
public sealed record HistoryPageRequest(string? Kind = null, HistoryCursor? After = null);
public sealed record HistoryPage(HistorySummary[] Items, HistoryCursor? Next);
public sealed record DefinitionKey(string Cafd, string Version, string Variant, VehicleMode Mode);
public sealed record CataloguePageRequest(DefinitionKey? After = null);
public sealed record DefinitionSummary(string Cafd, string Version, string Variant, VehicleMode Mode, string Source, int ParameterCount);
public sealed record CataloguePage(DefinitionSummary[] Items, DefinitionKey? Next);
public sealed record StoredRecord(Guid Id, string Kind, DateTimeOffset Timestamp, VehicleInfo Vehicle, bool Complete,
    int? FaultCount, System.Text.Json.JsonElement Data);
public sealed record Settings(int P2Milliseconds = 750, int P2ExtendedMilliseconds = 5000,
    string? DefaultAdapterId = null, int UiScalePercent = 100);
public sealed record VehicleOrder(string Chassis, string TypeCode, string ProductionDate, string[] Equipment,
    string? Paint, string? Upholstery);
public sealed record IntegrationLevels(string? Factory, string? Current, string? Last);
public sealed record FeatureResult<T>(Outcome Outcome, T? Value, string? Limitation = null);
public sealed record CodingSnapshot(Guid Id, DateTimeOffset Timestamp, VehicleInfo Vehicle, EcuTarget Ecu,
    string Variant, string Cafd, string Version, string Software, string RawHex);
public sealed record CompareRequest(Guid Before, Guid After);
public sealed record ImportRequest(string Json);
public sealed record ParameterDefinition(string Id, string Name, string Group, string? Description, int Offset,
    int Length, string Encoding, string? Mask = null, int Shift = 0, decimal Scale = 1,
    Dictionary<string, string>? Values = null);
public sealed record CodingDefinition(string Cafd, string Version, string Variant, VehicleMode Mode,
    int ByteLength, string Source, ParameterDefinition[] Parameters);
public sealed record DecodedParameter(string Id, string Name, string Group, string? Description,
    string RawHex, string? Value, Outcome Outcome);
public sealed record CodingDecode(Outcome Outcome, string? Source, string? Limitation,
    DecodedParameter[] Parameters, int[] UnmappedOffsets);
public sealed record ParameterDifference(string Id, string? Before, string? After);
public sealed record ByteDifference(int Offset, string? Before, string? After);
public sealed record CodingComparison(bool VersionMismatch, ParameterDifference[] Parameters, ByteDifference[] Bytes,
    Outcome ParameterOutcome, Outcome RawOutcome, string? ParameterLimitation);
