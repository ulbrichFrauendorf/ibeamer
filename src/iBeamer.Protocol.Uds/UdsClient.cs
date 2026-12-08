using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text;
using iBeamer.Domain;

namespace iBeamer.Protocol.Uds;

public enum DataIdentifier : ushort
{
    Vin = 0xF190,
    BootSoftware = 0xF180,
    ManufacturerSparePart = 0xF187,
    ManufacturerSoftware = 0xF188,
    ManufacturerSoftwareVersion = 0xF189,
    SerialNumber = 0xF18C,
    ManufacturerHardware = 0xF191,
    ObdSupported01To20 = 0xF400,
    ObdEngineCoolant = 0xF405,
    ObdIntakeAir = 0xF40F,
    ObdSupported41To60 = 0xF440,
    ObdEngineOil = 0xF45C,
    SimulatorIdentity = 0xFD01,
    SimulatorSafety = 0xFD02,
    SimulatorOrder = 0xFD03,
    SimulatorIntegration = 0xFD04,
    SimulatorCoding = 0xFD05,
    SimulatorInventory = 0xFD06,
    SimulatorTemperatures = 0xFD07
}

public sealed record Dtc(int Code, DtcStatus Status);
public sealed record DtcReport(byte AvailabilityMask, Dtc[] Records);

public sealed class UdsNegativeException(byte target, byte service, byte code)
    : IOException($"ECU 0x{target:X2} rejected service 0x{service:X2}: 0x{code:X2} ({Describe(code)}).")
{
    public byte Code { get; } = code;
    public bool Unsupported => Code is 0x11 or 0x12 or 0x31 or 0x7e or 0x7f;

    private static string Describe(byte code) => code switch
    {
        0x10 => "general reject",
        0x11 => "service not supported",
        0x12 => "subfunction not supported",
        0x13 => "incorrect message length or format",
        0x21 => "busy",
        0x22 => "conditions not correct",
        0x31 => "request out of range",
        0x33 => "security access denied",
        0x72 => "general programming failure",
        0x78 => "response pending",
        0x7e => "subfunction not supported in active session",
        0x7f => "service not supported in active session",
        _ => "unknown negative response"
    };
}

public sealed class UdsClient(IDiagnosticTransport transport, bool simulator, ResponseTiming initialTiming)
{
    private readonly ConcurrentDictionary<byte, ResponseTiming> sessionTimings = new();

    public async Task<byte[]> ReadDataAsync(byte address, DataIdentifier identifier, CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(identifier) || (!simulator && identifier is >= DataIdentifier.SimulatorIdentity and <= DataIdentifier.SimulatorTemperatures))
            throw new InvalidOperationException("Data identifier is outside the diagnostic allowlist.");
        var did = (ushort)identifier;
        byte[] request = [0x22, (byte)(did >> 8), (byte)did];
        var response = await SendAsync(address, request, cancellationToken);
        if (response.Length < 4 || !response.AsSpan(1, 2).SequenceEqual(request.AsSpan(1)))
            throw new InvalidDataException("UDS response did not echo the requested data identifier.");
        return response[3..];
    }

    public async Task<string> ReadVinAsync(byte address, CancellationToken cancellationToken)
    {
        var bytes = await ReadDataAsync(address, DataIdentifier.Vin, cancellationToken);
        if (bytes.Length != 17 || bytes.Any(value => value is < 0x30 or > 0x5a))
            throw new InvalidDataException("Invalid UDS VIN payload.");
        return Encoding.ASCII.GetString(bytes);
    }

    public async Task<DtcReport> ReadFaultsAsync(byte address, byte mask, CancellationToken cancellationToken)
    {
        var response = await SendAsync(address, [0x19, 0x02, mask], cancellationToken);
        if (response.Length < 3 || response[1] != 0x02 || (response.Length - 3) % 4 != 0)
            throw new InvalidDataException("Invalid UDS reportDTCByStatusMask response.");
        var records = new Dtc[(response.Length - 3) / 4];
        for (var index = 0; index < records.Length; index++)
        {
            var offset = 3 + index * 4;
            var code = response[offset] << 16 | response[offset + 1] << 8 | response[offset + 2];
            records[index] = new Dtc(code, (DtcStatus)response[offset + 3]);
        }
        return new DtcReport(response[2], records);
    }

    public async Task<byte[]?> ReadFaultRecordAsync(byte address, int code, byte record, bool extended,
        CancellationToken cancellationToken)
    {
        if (!simulator)
            throw new InvalidOperationException("The fault record layout is only defined for the simulator.");
        if (code is < 0 or > 0xffffff)
            throw new ArgumentOutOfRangeException(nameof(code));
        byte[] request = [0x19, extended ? (byte)6 : (byte)4, (byte)(code >> 16), (byte)(code >> 8), (byte)code, record];
        var response = await SendAsync(address, request, cancellationToken);
        if (response.Length < 6 || !response.AsSpan(1, 4).SequenceEqual(request.AsSpan(1, 4)))
            throw new InvalidDataException("Fault record response does not match its request.");
        if (response.Length == 6)
            return null;
        // Both synthetic record kinds contain one record number and one data byte.
        if (response.Length != 8 || response[6] != record)
            throw new InvalidDataException("Fault record number or payload does not match its request.");
        return response;
    }

    public async Task<ResponseTiming> StartReadSessionAsync(byte address, bool extended, CancellationToken cancellationToken)
    {
        byte session = extended ? (byte)3 : (byte)1;
        var response = await SendAsync(address, [0x10, session], cancellationToken);
        if (response.Length != 6 || response[1] != session)
            throw new InvalidDataException("UDS session response has invalid timing data.");
        var p2 = BinaryPrimitives.ReadUInt16BigEndian(response.AsSpan(2, 2));
        var p2Extended = BinaryPrimitives.ReadUInt16BigEndian(response.AsSpan(4, 2)) * 10;
        if (p2 == 0 || p2Extended == 0 || p2Extended > 30_000)
            throw new InvalidDataException("ECU advertised unsupported diagnostic timing.");
        var timing = new ResponseTiming(TimeSpan.FromMilliseconds(p2), TimeSpan.FromMilliseconds(p2Extended));
        sessionTimings[address] = timing;
        return timing;
    }

    public async Task TesterPresentAsync(byte address, CancellationToken cancellationToken)
    {
        var response = await SendAsync(address, [0x3e, 0], cancellationToken);
        if (response.Length != 2 || response[1] != 0)
            throw new InvalidDataException("Invalid UDS tester-present response.");
    }

    public async Task ClearSimulatorFaultGroupAsync(byte address, CancellationToken cancellationToken)
    {
        if (!simulator)
            throw new InvalidOperationException("Fault clearing requires a validated safety provider.");
        var response = await SendAsync(address, [0x14, 0xff, 0xff, 0xff], cancellationToken);
        if (response.Length != 1)
            throw new InvalidDataException("Invalid UDS clear response.");
    }

    private async Task<byte[]> SendAsync(byte target, byte[] request, CancellationToken cancellationToken)
    {
        var service = request[0];
        var response = await transport.ExchangeAsync(target, request, sessionTimings.GetValueOrDefault(target, initialTiming),
            data => data.Span is [0x7f, var original, 0x78] && original == service, cancellationToken);
        if (response is [0x7f, var echoed, var negative] && echoed == service)
            throw new UdsNegativeException(target, service, negative);
        if (response.Length == 0 || response[0] != service + 0x40)
            throw new InvalidDataException($"Invalid positive response from ECU 0x{target:X2} for service 0x{service:X2}.");
        return response;
    }
}
