using System.Text.Json;
using Invensys.Bmw.Application;
using Invensys.Bmw.Contracts;

namespace Invensys.Bmw.Diagnostics;

internal static class DiagnosticCatalogue
{
    internal sealed record Platform(string PlatformCode, string Version, bool InventoryVerified, string Source, EcuTarget[] Targets);
    internal sealed record FaultDefinition(byte Address, string Code, string Description);
    internal sealed record FaultDefinitions(string Version, string Source, FaultDefinition[] Entries);

    public static Platform F30 { get; } = Read<Platform>("f30-v1.json");
    public static FaultDefinitions SimulatorFaults { get; } = Read<FaultDefinitions>("simulator-v1.json");
    public static IReadOnlyDictionary<(byte Address, string Code), FaultDefinition> SimulatorFaultIndex { get; } =
        SimulatorFaults.Entries.ToDictionary(row => (row.Address, row.Code));

    private static T Read<T>(string name)
    {
        using var resource = typeof(DiagnosticCatalogue).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Missing embedded catalogue {name}.");
        return JsonSerializer.Deserialize<T>(resource, WireJson.Options)
            ?? throw new InvalidOperationException($"Invalid embedded catalogue {name}.");
    }
}
