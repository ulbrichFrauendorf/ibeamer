using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Invensys.Bmw.Protocol.Hsfz;

public sealed record Gateway(IPAddress Address, string Vin, byte LogicalAddress);

public static class Discovery
{
    public const int DiscoveryPort = 6811;

    public static async Task<Gateway[]> FindAsync(IPAddress local, IPEndPoint destination, TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        using var client = new UdpClient(new IPEndPoint(local, 0)) { EnableBroadcast = !IPAddress.IsLoopback(local) };
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        await client.SendAsync(new Frame(Control.Identification, []).Encode(), destination, deadline.Token);
        var results = new Dictionary<IPAddress, Gateway>();
        try
        {
            while (results.Count < 32)
            {
                var packet = await client.ReceiveAsync(deadline.Token);
                if (IPAddress.IsLoopback(local) != IPAddress.IsLoopback(packet.RemoteEndPoint.Address))
                    continue;
                var gateway = Parse(packet.Buffer, packet.RemoteEndPoint.Address);
                if (gateway is not null)
                    results[gateway.Address] = gateway;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The receive window bounds discovery, including success with zero vehicles.
        }
        return results.Values.ToArray();
    }

    public static Gateway? Parse(ReadOnlySpan<byte> datagram, IPAddress address)
    {
        Frame frame;
        try { frame = Frame.Decode(datagram); }
        catch (InvalidDataException) { return null; }

        if (frame.Control != Control.Identification || frame.Body.Length is < 32 or > 512)
            return null;
        var identity = Encoding.ASCII.GetString(frame.Body);
        const string gatewayMarker = "DIAGADR";
        const string vinMarker = "BMWVIN";
        var vinStart = identity.IndexOf(vinMarker, StringComparison.Ordinal);
        var macStart = identity.IndexOf("BMWMAC", StringComparison.Ordinal);
        if (!identity.StartsWith(gatewayMarker, StringComparison.Ordinal) || macStart <= gatewayMarker.Length ||
            vinStart <= macStart || identity.Length < vinStart + vinMarker.Length + 17)
            return null;
        if (!byte.TryParse(identity.AsSpan(gatewayMarker.Length, macStart - gatewayMarker.Length).Trim(),
                NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var gateway))
            return null;
        var vin = identity.Substring(vinStart + vinMarker.Length, 17);
        return IsVin(vin) ? new Gateway(address, vin, gateway) : null;
    }

    public static bool IsVin(string vin) => vin.Length == 17 &&
        vin.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'Z' && c is not ('I' or 'O' or 'Q'));
}
