using System.Net;
using System.Net.NetworkInformation;
using System.Text.RegularExpressions;
using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Search;

// This computer's networks as its system lists them, those where a device
// may be.
internal sealed partial class ComputerNetworks : IComputerNetworks
{
    public IReadOnlyList<SearchNetwork> All()
    {
        try
        {
            return [.. NetworkInterface.GetAllNetworkInterfaces()
                .Where(card => card.OperationalStatus == OperationalStatus.Up && card.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(Of)
                .OfType<SearchNetwork>()];
        }
        catch (NetworkInformationException)
        {
            // The system would not list them; ranges can still be searched.
            return [];
        }
    }

    // The network of one address of an interface; null where no device can
    // be:
    // - IPv6, whose networks are too large to go through;
    // - a loopback address;
    // - an address that is a network by itself, as a VPN's often is;
    // - the bridges to this computer's own containers and virtual machines.
    internal static SearchNetwork? Of(string id, string name, PhysicalAddress own, IPAddress address, int prefixLength) =>
        Ipv4.Is(address) && !IPAddress.IsLoopback(address)
            && address.GetAddressBytes() is not [0, ..]
            && prefixLength is > 0 and < 32
            && !InternalName().IsMatch(name)
            ? new SearchNetwork(name, new ProbeLink(id, own, address, Network(address, prefixLength)))
            : null;

    // An interface that goes away while it is read is none.
    private static List<SearchNetwork?> Of(NetworkInterface card)
    {
        try
        {
            return [.. card.GetIPProperties().UnicastAddresses
                .Where(unicast => Ipv4.Is(unicast.Address))
                .Select(unicast => Of(card.Id, card.Name, card.GetPhysicalAddress(), unicast.Address, unicast.PrefixLength))];
        }
        catch (NetworkInformationException)
        {
            return [];
        }
    }

    private static System.Net.IPNetwork Network(IPAddress address, int prefixLength) =>
        new(Ipv4.Address(Ipv4.Number(address) & (uint.MaxValue << (32 - prefixLength))), prefixLength);

    // Docker's default bridge, those it makes for its networks, libvirt's,
    // Hyper-V's default switch and WSL's. A bridge a person named, or a
    // virtual adapter a PLC's simulator is on, stays.
    [GeneratedRegex(@"\A(?:docker\d+|br-[0-9a-f]{12}|virbr\d+|vEthernet \((?:Default Switch|WSL).*\))\z", RegexOptions.CultureInvariant)]
    private static partial Regex InternalName();
}
