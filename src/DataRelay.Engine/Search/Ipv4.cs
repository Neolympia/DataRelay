using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace DataRelay.Engine.Search;

// An IPv4 address as the number it is, so addresses can be counted through.
internal static class Ipv4
{
    private const int Bits = 32;

    public static bool Is(IPAddress address) => address.AddressFamily == AddressFamily.InterNetwork;

    public static uint Number(IPAddress address) => BinaryPrimitives.ReadUInt32BigEndian(address.GetAddressBytes());

    public static IPAddress Address(uint number)
    {
        byte[] bytes = new byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, number);
        return new IPAddress(bytes);
    }

    // The first and the last address a device may have in the network: the
    // network's own and its broadcast one are nobody's, but a network of two
    // has neither.
    public static (uint First, uint Last) Hosts(System.Net.IPNetwork network)
    {
        uint first = Number(network.BaseAddress);
        uint last = first | (uint)((1UL << (Bits - network.PrefixLength)) - 1);
        return network.PrefixLength >= Bits - 1 ? (first, last) : (first + 1, last - 1);
    }
}
