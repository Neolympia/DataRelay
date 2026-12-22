using System.Net;
using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Search;

// One of this computer's networks as a search goes through it, with the
// interface's name as a person knows it.
internal sealed record SearchNetwork(string Name, ProbeLink Link)
{
    // The network of an address the system gave when nothing else did: a
    // computer wired straight to a PLC is on one. Its cable is listened on
    // and whoever answers there is asked, but no address of it is likelier
    // than another, so none is gone through.
    public bool IsLinkLocal { get; } = Link.Address.GetAddressBytes() is [169, 254, ..];

    // The addresses a device may have there but this computer's own: all of
    // them, or in a network larger than SearchRange.MostAddresses that many
    // around this computer's, where its neighbours are likeliest.
    public IEnumerable<IPAddress> Addresses()
    {
        if (IsLinkLocal)
        {
            yield break;
        }

        (uint first, uint last) = Ipv4.Hosts(Link.Network);
        uint own = Ipv4.Number(Link.Address);
        ulong count = (ulong)last - first + 1;
        if (count > SearchRange.MostAddresses)
        {
            long start = Math.Clamp((long)own - (SearchRange.MostAddresses / 2), first, (long)last - SearchRange.MostAddresses + 1);
            first = (uint)start;
            count = SearchRange.MostAddresses;
        }

        for (uint at = 0; at < count; at++)
        {
            if (first + at != own)
            {
                yield return Ipv4.Address(first + at);
            }
        }
    }

    // Whether a device may have the address there, asked or not by the
    // search.
    public bool Reaches(IPAddress address) =>
        Ipv4.Is(address) && Ipv4.Number(address) is var number
        && Ipv4.Hosts(Link.Network) is var (first, last) && number >= first && number <= last
        && !address.Equals(Link.Address);
}
