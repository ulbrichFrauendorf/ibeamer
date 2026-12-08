using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using iBeamer.Application;
using iBeamer.Contracts;
using iBeamer.Domain;
using iBeamer.Protocol.Hsfz;
using iBeamer.Protocol.Uds;

namespace iBeamer.Diagnostics;

public sealed class VehicleDiagnostics(Action<PacketMetadata>? observe = null,
    Action<bool, Frame>? captureSimulator = null) : IVehicleDiagnostics
{
    private const byte Gateway = 0x10;
    private const string FixtureVin = "ZZZ00000000000001";
    private const int SimulatorTcpPort = 6801;
    private const int SimulatorUdpPort = 6811;
    private static readonly EcuTarget[] SimulationTargets = [
        new(Gateway, "SIM ZGW", "Simulated central gateway"),
        new(0xa0, "SIM FEM_BODY", "Simulated front electronic module"),
        new(0xa1, "SIM DME", "Simulated engine electronics"),
        new(0xa2, "SIM EGS", "Simulated automatic gearbox electronics")];

    private HsfzConnection? connection;
    private UdsClient? uds;
    private VehicleInfo? identity;
    private IPEndPoint? endpoint;
    private IPAddress? localAddress;
    private Settings settings = new();
    private EcuTarget[] simulatedInventory = [];

    public Guid SessionId { get; private set; }
    public ConnectionStatus Status => new(connection?.IsConnected == true && identity is not null, identity, SessionId);
    private bool IsSimulator => identity?.Mode == VehicleMode.Simulator;

    public Adapter[] GetAdapters() => EnetInterface.Enumerate().Select(network => network.Adapter).ToArray();

    public async Task<DiscoveredVehicle[]> DiscoverAsync(DiscoverRequest request, CancellationToken ct)
    {
        var simulated = request.Mode == VehicleMode.Simulator;
        if (!simulated && request.Port is not null)
            throw new OperationRejectedException("Live discovery uses the standard HSFZ port.");
        var network = simulated ? null : EnetInterface.Select(request.AdapterId);
        var source = network?.Ip ?? IPAddress.Loopback;
        var destination = network?.Broadcast ?? IPAddress.Loopback;
        var port = ValidatePort(request.Port ?? (simulated ? SimulatorUdpPort : Discovery.DiscoveryPort));
        var found = await Discovery.FindAsync(source, new IPEndPoint(destination, port), TimeSpan.FromMilliseconds(900), ct);
        return found.Where(item => item.GatewayIsSupported(simulated))
            .Select(item => new DiscoveredVehicle(item.Address.ToString(), item.Vin, item.LogicalAddress, request.Mode,
                network?.Adapter.Id ?? "loopback")).ToArray();
    }

    public async Task<ConnectionStatus> ConnectAsync(ConnectRequest request, Settings settings, CancellationToken ct)
    {
        var simulated = request.Mode == VehicleMode.Simulator;
        if (!IPAddress.TryParse(request.Address, out var address) || address.AddressFamily != AddressFamily.InterNetwork ||
            address.ToString() != request.Address || address.Equals(IPAddress.Any) || address.Equals(IPAddress.Broadcast) ||
            address.GetAddressBytes()[0] >= 224 || IPAddress.IsLoopback(address) != simulated ||
            (simulated && !address.Equals(IPAddress.Loopback)))
            throw new OperationRejectedException("Enter a unicast IPv4 address matching the selected connection mode.");
        if (!simulated && request.Port is not null)
            throw new OperationRejectedException("Live ENET requires the standard HSFZ TCP port.");
        if (request.Platform is not null && (simulated || request.Platform != DiagnosticCatalogue.F30.PlatformCode))
            throw new OperationRejectedException("The selected platform does not have a live ENET catalogue.");
        if (request.ExpectedVin is { } expected && !Discovery.IsVin(expected))
            throw new OperationRejectedException("The expected VIN must contain 17 valid VIN characters.");

        var source = simulated ? IPAddress.Loopback : EnetInterface.Select(request.AdapterId).Ip;
        await DisconnectAsync();
        this.settings = settings;
        localAddress = source;
        endpoint = new IPEndPoint(address, ValidatePort(request.Port ?? (simulated ? SimulatorTcpPort : HsfzConnection.DiagnosticPort)));
        try
        {
            var vin = await OpenAsync(request.Mode, request.ExpectedVin, ct);
            identity = new VehicleInfo(vin, request.Mode, simulated ? "F30 (simulated)" : null,
                simulated ? "320i (simulated)" : null, address.ToString(), Gateway, "HSFZ / UDS",
                SelectedPlatform: request.Platform);
            SessionId = Guid.NewGuid();
            if (simulated)
            {
                var safety = await SafetyAsync(ct);
                var addresses = await uds!.ReadDataAsync(Gateway, DataIdentifier.SimulatorInventory, ct);
                if (addresses.Length == 0 || !addresses.Contains(Gateway) ||
                    addresses.Distinct().Count() != addresses.Length ||
                    addresses.Any(value => SimulationTargets.All(target => target.Address != value)))
                    throw new InvalidDataException("The simulator reported an invalid ECU inventory.");
                simulatedInventory = addresses.Select(value => SimulationTargets.Single(target => target.Address == value)).ToArray();
                identity = identity with { IgnitionOn = safety.Ignition, Voltage = safety.Voltage };
            }
            return Status;
        }
        catch
        {
            await DisconnectAsync();
            throw;
        }
    }

    private async Task<string> OpenAsync(VehicleMode mode, string? expectedVin, CancellationToken ct)
    {
        connection = await HsfzConnection.ConnectAsync(localAddress!, endpoint!, TimeSpan.FromSeconds(5), observe, ct,
            mode == VehicleMode.Simulator ? captureSimulator : null);
        uds = new UdsClient(connection, mode == VehicleMode.Simulator, new ResponseTiming(
            TimeSpan.FromMilliseconds(settings.P2Milliseconds), TimeSpan.FromMilliseconds(settings.P2ExtendedMilliseconds)));
        try
        {
            var vin = await uds.ReadVinAsync(Gateway, ct);
            ValidateVin(vin, mode, expectedVin);
            return vin;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private static void ValidateVin(string vin, VehicleMode mode, string? expected)
    {
        if (!Discovery.IsVin(vin) || (vin == FixtureVin) != (mode == VehicleMode.Simulator) ||
            (expected is not null && !string.Equals(vin, expected, StringComparison.Ordinal)))
            throw new OperationRejectedException("VIN did not match the requested vehicle or connection mode.");
    }

    public async Task<ConnectionStatus> DisconnectAsync()
    {
        SessionId = Guid.Empty;
        identity = null;
        simulatedInventory = [];
        endpoint = null;
        if (connection is not null)
            await connection.DisposeAsync();
        connection = null;
        uds = null;
        return Status;
    }

    public async Task<VehicleInfo> IdentifyAsync(CancellationToken ct)
    {
        var current = Identity();
        var client = await ReadClientAsync(reconnect: false, ct);
        var observed = await client.ReadVinAsync(Gateway, ct);
        try { ValidateVin(observed, current.Mode, current.Vin); }
        catch (OperationRejectedException)
        {
            await DisconnectAsync();
            throw;
        }
        return current;
    }

    public EcuTarget[] Targets()
    {
        _ = Identity();
        return IsSimulator ? [.. simulatedInventory] : [.. DiagnosticCatalogue.F30.Targets];
    }

    public async Task<TemperatureSnapshot> ReadTemperaturesAsync(CancellationToken ct)
    {
        var current = Identity();
        var session = SessionId;
        var started = DateTimeOffset.UtcNow;
        if (current.Mode == VehicleMode.Live && current.SelectedPlatform != DiagnosticCatalogue.F30.PlatformCode)
            return new(session, started, current.Mode, [], "Select BMW F30 when connecting to check for supported engine temperatures.");

        async Task<FeatureResult<byte[]>> Read(byte address, DataIdentifier identifier)
        {
            try
            {
                var client = await ReadClientAsync(reconnect: false, ct);
                return new(Outcome.Available, await client.ReadDataAsync(address, identifier, ct));
            }
            catch (Exception error) when (IsDiagnosticError(error))
            {
                return new(Classify(error), null, ErrorText(error));
            }
        }

        if (current.Mode == VehicleMode.Simulator)
            return new(session, started, current.Mode, await TemperatureTelemetry.ReadSimulatorAsync(simulatedInventory, Read), null);

        var readings = await TemperatureTelemetry.ReadStandardAsync(Read);
        return new(session, started, current.Mode, readings,
            "Only supported standard engine channels are read. Live gearbox and other BMW-specific temperatures require verified definitions for the connected ECU variants.");
    }

    public async Task<EcuInfo> IdentifyEcuAsync(byte address, CancellationToken ct)
    {
        var target = Target(address);
        var result = new EcuInfo(target, Outcome.Available);
        try
        {
            var client = await ReadClientAsync(reconnect: true, ct);
            var vin = await client.ReadVinAsync(address, ct);
            ValidateVin(vin, Identity().Mode, Identity().Vin);
            result = result with { Vin = vin };
            if (!IsSimulator)
            {
                result = result with { Hardware = await ReadOptionalIdentificationAsync(client, address, DataIdentifier.ManufacturerHardware, ct) };
                result = result with { Software = await ReadOptionalIdentificationAsync(client, address, DataIdentifier.ManufacturerSoftware, ct) };
                result = result with { SparePart = await ReadOptionalIdentificationAsync(client, address, DataIdentifier.ManufacturerSparePart, ct) };
                result = result with { SerialNumber = await ReadOptionalIdentificationAsync(client, address, DataIdentifier.SerialNumber, ct) };
                result = result with { BootSoftware = await ReadOptionalIdentificationAsync(client, address, DataIdentifier.BootSoftware, ct) };
                return result with { SoftwareVersion = await ReadOptionalIdentificationAsync(client, address, DataIdentifier.ManufacturerSoftwareVersion, ct) };
            }
            result = result with { Hardware = await ReadOptionalIdentificationAsync(client, address, DataIdentifier.ManufacturerHardware, ct, syntheticText: true) };
            result = result with { Software = await ReadOptionalIdentificationAsync(client, address, DataIdentifier.ManufacturerSoftware, ct, syntheticText: true) };
            var cafd = address == 0xa0 ? Encoding.ASCII.GetString(await client.ReadDataAsync(address, DataIdentifier.SimulatorIdentity, ct)) : null;
            return result with { Cafd = cafd };
        }
        catch (Exception error) when (IsDiagnosticError(error))
        {
            return result with { Outcome = Classify(error), Error = ErrorText(error) };
        }
    }

    private static async Task<string?> ReadOptionalIdentificationAsync(UdsClient client, byte address, DataIdentifier did,
        CancellationToken ct, bool syntheticText = false)
    {
        try
        {
            var bytes = await client.ReadDataAsync(address, did, ct);
            return syntheticText ? Encoding.ASCII.GetString(bytes) : "0x" + Convert.ToHexString(bytes);
        }
        catch (UdsNegativeException error) when (error.Unsupported)
        {
            return null;
        }
    }

    public Capabilities GetCapabilities(byte address)
    {
        _ = Target(address);
        return IsSimulator
            ? new Capabilities(true, true, address is 0xa0 or 0xa1, address == 0xa0, null)
            : new Capabilities(true, false, false, false, "F30 ECU inventory, detailed records and stationary safety signals require vehicle validation.");
    }

    public async Task<EcuScanResult> ReadFaultsAsync(FaultReadRequest request, bool reconnect, CancellationToken ct)
    {
        var target = Target(request.Address);
        try
        {
            var client = await ReadClientAsync(reconnect, ct);
            var result = await client.ReadFaultsAsync(target.Address, request.StatusMask, ct);
            var faults = result.Records.Select(dtc =>
            {
                var code = dtc.Code.ToString("X6", CultureInfo.InvariantCulture);
                var definition = IsSimulator ? DiagnosticCatalogue.SimulatorFaultIndex.GetValueOrDefault((target.Address, code)) : null;
                return new Fault(code, (byte)dtc.Status, Enum.GetValues<DtcStatus>().Where(flag => dtc.Status.HasFlag(flag))
                    .Select(flag => flag.ToString()).ToArray(), definition?.Description, null,
                    definition is null ? null : DiagnosticCatalogue.SimulatorFaults.Version);
            }).ToArray();
            return new EcuScanResult(target, Outcome.Available, result.AvailabilityMask, faults, null,
                GetCapabilities(target.Address).ClearFaults);
        }
        catch (Exception error) when (IsDiagnosticError(error))
        {
            return new EcuScanResult(target, Classify(error), null, [], ErrorText(error));
        }
    }

    public async Task<FaultDetails> ReadDetailsAsync(FaultDetailRequest request, CancellationToken ct)
    {
        _ = Target(request.Address);
        if (!IsSimulator)
            return new FaultDetails(Outcome.Unsupported, null, "The live ECU fault-record layout is unverified.");
        if (request.Code is not { Length: 6 } || !int.TryParse(request.Code, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code)
            || request.Kind is not ("snapshot" or "extended") || request.Record != 1)
            throw new OperationRejectedException("Select a fault, record 1, and a snapshot or extended record.");
        try
        {
            var client = await ReadClientAsync(reconnect: true, ct);
            var response = await client.ReadFaultRecordAsync(request.Address, code, request.Record, request.Kind == "extended", ct);
            return response is null
                ? new FaultDetails(Outcome.Unavailable, null, "The simulator did not return the requested fault record.")
                : new FaultDetails(Outcome.Available, Convert.ToHexString(response), "Raw simulator UDS fault record.");
        }
        catch (Exception error) when (IsDiagnosticError(error))
        {
            return new FaultDetails(Classify(error), null, ErrorText(error));
        }
    }

    public async Task VerifySimulatorClearSafetyAsync(CancellationToken ct)
    {
        if (!IsSimulator || !Status.Connected || endpoint?.Address.Equals(IPAddress.Loopback) != true)
            throw new OperationRejectedException("Fault clearing is available only on the loopback simulator. Live safety signals are unverified.");
        var safety = await SafetyAsync(ct);
        if (!safety.Stationary || !safety.Ignition || safety.Voltage < 12)
            throw new OperationRejectedException("The simulator must be stationary with ignition on and at least 12 V.");
    }

    private async Task<(bool Stationary, bool Ignition, decimal Voltage)> SafetyAsync(CancellationToken ct)
    {
        var client = await ReadClientAsync(reconnect: false, ct);
        var signal = await client.ReadDataAsync(Gateway, DataIdentifier.SimulatorSafety, ct);
        if (signal is not [0 or 1, 0 or 1, > 0])
            throw new InvalidDataException("Invalid simulator safety telemetry.");
        return (signal[0] == 0, signal[1] == 1, signal[2] / 10m);
    }

    public async Task SendApprovedClearAsync(byte address, CancellationToken ct)
    {
        if (!GetCapabilities(address).ClearFaults)
            throw new OperationRejectedException("Fault clearing is unavailable for this target.");
        var client = await ReadClientAsync(reconnect: false, ct);
        try { await client.ClearSimulatorFaultGroupAsync(address, ct); }
        catch (UdsNegativeException error) { throw new OperationRejectedException(error.Message); }
    }

    public Task<FeatureResult<VehicleOrder>> ReadOrderAsync(CancellationToken ct) =>
        ReadFeatureAsync<VehicleOrder>(DataIdentifier.SimulatorOrder, "F30 FA/VO read procedure is unverified.", ct);

    public Task<FeatureResult<IntegrationLevels>> ReadIntegrationAsync(CancellationToken ct) =>
        ReadFeatureAsync<IntegrationLevels>(DataIdentifier.SimulatorIntegration, "F30 integration-level read procedure is unverified.", ct);

    private async Task<FeatureResult<T>> ReadFeatureAsync<T>(DataIdentifier did, string limitation, CancellationToken ct)
    {
        _ = Identity();
        if (!IsSimulator)
            return new FeatureResult<T>(Outcome.Unsupported, default, limitation);
        var client = await ReadClientAsync(reconnect: true, ct);
        var raw = await client.ReadDataAsync(Gateway, did, ct);
        var result = JsonSerializer.Deserialize<T>(raw, WireJson.Options);
        return new FeatureResult<T>(Outcome.Available, result ?? throw new InvalidDataException("Empty simulator configuration."));
    }

    public async Task<FeatureResult<CodingSnapshot>> ReadCodingAsync(byte address, CancellationToken ct)
    {
        var target = Target(address);
        if (!IsSimulator || address != 0xa0)
            return new FeatureResult<CodingSnapshot>(Outcome.Unsupported, null, "A verified coding-read procedure is unavailable for this ECU.");
        var client = await ReadClientAsync(reconnect: true, ct);
        var identification = Encoding.ASCII.GetString(await client.ReadDataAsync(address, DataIdentifier.SimulatorIdentity, ct)).Split('|');
        if (identification is not [var cafd, var version] || string.IsNullOrWhiteSpace(cafd) || string.IsNullOrWhiteSpace(version))
            throw new InvalidDataException("Invalid simulator CAFD identity.");
        var software = Encoding.ASCII.GetString(await client.ReadDataAsync(address, DataIdentifier.ManufacturerSoftware, ct));
        var raw = await client.ReadDataAsync(address, DataIdentifier.SimulatorCoding, ct);
        return new FeatureResult<CodingSnapshot>(Outcome.Available,
            new CodingSnapshot(Guid.NewGuid(), DateTimeOffset.UtcNow, Identity(), target, "SIM-FEM", cafd, version, software, Convert.ToHexString(raw)));
    }

    private async Task<UdsClient> ReadClientAsync(bool reconnect, CancellationToken ct)
    {
        var current = Identity();
        if (connection?.IsConnected != true)
        {
            if (!reconnect)
                throw new OperationRejectedException("The diagnostic connection is unavailable. Reconnect first.");
            if (connection is not null)
                await connection.DisposeAsync();
            await OpenAsync(current.Mode, current.Vin, ct);
            SessionId = Guid.NewGuid();
        }
        return uds!;
    }

    private static int ValidatePort(int port) => port is >= 1 and <= 65535 ? port :
        throw new OperationRejectedException("Port must be between 1 and 65535.");

    private VehicleInfo Identity() => identity ?? throw new OperationRejectedException("Connect to a vehicle first.");
    private EcuTarget Target(byte address) => Targets().SingleOrDefault(target => target.Address == address)
        ?? throw new OperationRejectedException("The ECU address is outside the selected catalogue.");

    private static bool IsDiagnosticError(Exception error) =>
        error is TimeoutException or IOException or InvalidDataException or SocketException or OperationRejectedException;

    private static Outcome Classify(Exception error) => error switch
    {
        TimeoutException => Outcome.TimedOut,
        UdsNegativeException { Unsupported: true } => Outcome.Unsupported,
        UdsNegativeException => Outcome.Rejected,
        InvalidDataException => Outcome.Invalid,
        _ => Outcome.Unavailable
    };

    private static string ErrorText(Exception error) => error is SocketException ? "The ENET socket is unavailable." : error.Message;

    public async ValueTask DisposeAsync() => await DisconnectAsync();
}

internal static class GatewayPolicy
{
    public static bool GatewayIsSupported(this Gateway gateway, bool simulated) =>
        gateway.LogicalAddress == 0x10 && (gateway.Vin == "ZZZ00000000000001") == simulated;
}
