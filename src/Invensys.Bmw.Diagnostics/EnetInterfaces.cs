using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Invensys.Bmw.Application;
using Invensys.Bmw.Contracts;

namespace Invensys.Bmw.Diagnostics;

internal sealed record EnetInterface(Adapter Adapter, IPAddress Ip, IPAddress Broadcast)
{
    public static EnetInterface[] Enumerate() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(network => network.OperationalStatus == OperationalStatus.Up && network.NetworkInterfaceType is
            NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetFx or NetworkInterfaceType.FastEthernetT)
        .SelectMany(network => network.GetIPProperties().UnicastAddresses
            .Where(info => info.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(info.Address))
            .Select(info => new EnetInterface(new Adapter($"{network.Id}/{info.Address}", network.Name, info.Address.ToString()),
                info.Address, BroadcastAddress(info.Address, info.IPv4Mask))))
        .ToArray();

    public static EnetInterface Select(string? id) => Enumerate().SingleOrDefault(network => network.Adapter.Id == id)
        ?? throw new OperationRejectedException("Select an available Ethernet interface with an IPv4 address.");

    private static IPAddress BroadcastAddress(IPAddress address, IPAddress mask) =>
        new(address.GetAddressBytes().Zip(mask.GetAddressBytes(), (ip, bits) => (byte)(ip | ~bits)).ToArray());
}
