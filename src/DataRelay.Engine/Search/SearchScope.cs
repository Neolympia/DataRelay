using System.Net;

namespace DataRelay.Engine.Search;

// Where one search goes: this computer's networks as they were when it
// began, and the ranges asked for. Only what is in it is ever asked: a device
// may say any address is its own, and a search must not be led off the plant.
internal sealed class SearchScope(IReadOnlyList<SearchNetwork> networks, IReadOnlyList<SearchRange> ranges)
{
    public IReadOnlyList<SearchNetwork> Networks => networks;

    // The sources that go by address, in their order: networks, then ranges.
    public IReadOnlyList<SearchPlace> Places() =>
    [
        .. networks.Select(network => new SearchPlace(SearchSourceKind.Network, network.Link.Network.ToString(), network.Name)),
        .. ranges.Select(range => new SearchPlace(SearchSourceKind.Range, $"{range.First} - {range.Last}", null)),
    ];

    // Every address to ask once, each of the first source that has it, and
    // none of this computer's own.
    public IReadOnlyList<(IPAddress Address, int Source)> Addresses()
    {
        HashSet<IPAddress> seen = [.. networks.Select(network => network.Link.Address)];
        return [.. networks.Select(network => network.Addresses())
            .Concat(ranges.Select(range => range.Addresses()))
            .SelectMany((addresses, source) => addresses.Select(address => (address, source)))
            .Where(entry => seen.Add(entry.address))];
    }

    // The source an address is of, or null when it is of none. This
    // computer's own address is none's.
    public int? SourceOf(IPAddress address)
    {
        if (networks.Any(network => network.Link.Address.Equals(address)))
        {
            return null;
        }

        int network = networks.ToList().FindIndex(each => each.Reaches(address));
        if (network >= 0)
        {
            return network;
        }

        int range = ranges.ToList().FindIndex(each => each.Contains(address));
        return range >= 0 ? networks.Count + range : null;
    }
}
