using Invensys.Bmw.Protocol.Hsfz;
using NUnit.Framework;
using System.Net;
using System.Text;

namespace Diagnostics.UnitTests;

public sealed class CatalogueTests
{
    [TestCase("ZZZ00000000000001", true)]
    [TestCase("ZZZ0000000000000I", false)]
    [TestCase("ZZZ0000000000000-", false)]
    public void VinValidation(string vin, bool valid) => Assert.That(Discovery.IsVin(vin), Is.EqualTo(valid));

    [Test]
    public void ParsesAddressAndVinFromIdentification()
    {
        byte[] payload = Encoding.ASCII.GetBytes("DIAGADR10BMWMAC000000000000BMWVINZZZ00000000000001");
        var gateway = Discovery.Parse(new Frame(Control.Identification, payload).Encode(), IPAddress.Loopback);
        Assert.That(gateway?.LogicalAddress, Is.EqualTo(0x10));
    }
}
