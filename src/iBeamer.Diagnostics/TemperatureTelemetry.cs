using System.Buffers.Binary;
using iBeamer.Contracts;
using iBeamer.Protocol.Uds;

namespace iBeamer.Diagnostics;

internal static class TemperatureTelemetry
{
    // The simulator channel identifiers and the FD07 layout are local fixtures.
    private static readonly (byte Address, byte Channel, string Id, string Name)[] SimulatorChannels =
    [
        (0x10, 1, "gateway-electronics", "Gateway electronics"),
        (0xa0, 1, "body-electronics", "Body module electronics"),
        (0xa1, 1, "engine-coolant", "Engine coolant"),
        (0xa1, 2, "engine-oil", "Engine oil"),
        (0xa1, 3, "intake-air", "Intake air"),
        (0xa1, 4, "engine-electronics", "Engine control module electronics"),
        (0xa2, 1, "gearbox-fluid", "Gearbox fluid"),
        (0xa2, 2, "gearbox-electronics", "Gearbox control module electronics")
    ];

    // This physical address and the standardized channels are documented in PROTOCOL-UDS.md.
    private const byte EngineAddress = 0x12;
    private static readonly (DataIdentifier Support, int Bit, DataIdentifier Did, string Id, string Name)[] StandardChannels =
    [
        (DataIdentifier.ObdSupported01To20, 27, DataIdentifier.ObdEngineCoolant, "engine-coolant", "Engine coolant"),
        (DataIdentifier.ObdSupported01To20, 17, DataIdentifier.ObdIntakeAir, "intake-air", "Intake air"),
        (DataIdentifier.ObdSupported41To60, 4, DataIdentifier.ObdEngineOil, "engine-oil", "Engine oil")
    ];

    public static async Task<TemperatureReading[]> ReadStandardAsync(Func<byte, DataIdentifier, Task<FeatureResult<byte[]>>> read)
    {
        List<TemperatureReading> readings = [];
        foreach (var group in StandardChannels.GroupBy(row => row.Support))
        {
            var support = await read(EngineAddress, group.Key);
            foreach (var channel in group)
            {
                var value = await ReadStandardChannelAsync(support, channel.Bit, channel.Did, read);
                readings.Add(new(channel.Id, channel.Name, "DME", value.Value, value.Outcome, value.Limitation));
            }
        }
        readings.Add(new("gearbox-fluid", "Gearbox fluid", "EGS", null, Outcome.Unsupported,
            "No verified live measurement definition for the selected gearbox variant."));
        return readings.ToArray();
    }

    private static async Task<FeatureResult<decimal?>> ReadStandardChannelAsync(FeatureResult<byte[]> support, int bit,
        DataIdentifier did, Func<byte, DataIdentifier, Task<FeatureResult<byte[]>>> read)
    {
        if (support.Value is null)
            return new(support.Outcome, null, support.Limitation);
        if (support.Value.Length != sizeof(uint))
            return new(Outcome.Invalid, null, "The supported-channel bitmap has an invalid length.");
        if ((BinaryPrimitives.ReadUInt32BigEndian(support.Value) & (1u << bit)) == 0)
            return new(Outcome.Unsupported, null, "The engine ECU did not advertise this channel.");
        var response = await read(EngineAddress, did);
        return response.Value switch
        {
            null => new(response.Outcome, null, response.Limitation),
            [var value] => new(Outcome.Available, value - 40),
            _ => new(Outcome.Invalid, null, "The standard temperature payload must contain one byte.")
        };
    }

    public static async Task<TemperatureReading[]> ReadSimulatorAsync(EcuTarget[] inventory,
        Func<byte, DataIdentifier, Task<FeatureResult<byte[]>>> read)
    {
        List<TemperatureReading> readings = [];
        foreach (var target in inventory)
        {
            var channels = SimulatorChannels.Where(channel => channel.Address == target.Address).ToArray();
            if (channels.Length == 0)
                continue;
            var response = await read(target.Address, DataIdentifier.SimulatorTemperatures);
            var values = response.Value is null ? null : DecodeSimulator(response.Value, channels.Select(row => row.Channel));
            foreach (var channel in channels)
            {
                var reading = new TemperatureReading(channel.Id, channel.Name, target.Name, null, response.Outcome, response.Limitation);
                if (response.Value is not null)
                    reading = values switch
                    {
                        null => reading with { Outcome = Outcome.Invalid, Detail = "Invalid synthetic temperature payload." },
                        _ when values.TryGetValue(channel.Channel, out var celsius) => reading with { Celsius = celsius },
                        _ => reading with { Outcome = Outcome.Unavailable, Detail = "The simulator did not report this channel." }
                    };
                readings.Add(reading);
            }
        }
        return readings.ToArray();
    }

    private static Dictionary<byte, decimal>? DecodeSimulator(ReadOnlySpan<byte> bytes, IEnumerable<byte> channels)
    {
        if (bytes.Length < 1 || bytes[0] != 1 || (bytes.Length - 1) % 3 != 0)
            return null;
        Dictionary<byte, decimal> values = [];
        for (var offset = 1; offset < bytes.Length; offset += 3)
            if (!channels.Contains(bytes[offset]) || !values.TryAdd(bytes[offset],
                BinaryPrimitives.ReadInt16BigEndian(bytes.Slice(offset + 1, 2)) / 10m))
                return null;
        return values;
    }
}
