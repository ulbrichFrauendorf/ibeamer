using Invensys.Bmw.Contracts;
using Invensys.Bmw.Diagnostics;
using NUnit.Framework;

namespace VehicleIntegrationTests;

public sealed class PhysicalF30Tests
{
    [Test]
    [Explicit("Opt-in physical ENET validation requires operator authorization and a VIN-pinned target.")]
    [Category("PhysicalVehicle")]
    public async Task VerifyGatewayVinReadOnly()
    {
        if (Environment.GetEnvironmentVariable("INVENSYS_BMW_ALLOW_PHYSICAL_READ") != "1")
        {
            Assert.Ignore("Physical read opt-in is missing.");
            return;
        }
        var address = Environment.GetEnvironmentVariable("INVENSYS_BMW_PHYSICAL_IPV4");
        var adapter = Environment.GetEnvironmentVariable("INVENSYS_BMW_PHYSICAL_ADAPTER");
        var vin = Environment.GetEnvironmentVariable("INVENSYS_BMW_EXPECTED_VIN");
        if (string.IsNullOrWhiteSpace(address) || string.IsNullOrWhiteSpace(adapter) || string.IsNullOrWhiteSpace(vin))
        {
            Assert.Ignore("Physical IPv4, adapter ID and expected VIN are required.");
            return;
        }
        await using var diagnostics = new VehicleDiagnostics();
        var ct = TestContext.CurrentContext.CancellationToken;
        var result = await diagnostics.ConnectAsync(new ConnectRequest(VehicleMode.Live, address, adapter, ExpectedVin: vin), new Settings(), ct);
        Assert.That(result.Vehicle?.Vin, Is.EqualTo(vin));
    }
}
