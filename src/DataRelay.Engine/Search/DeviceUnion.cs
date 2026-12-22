using System.Net;
using System.Net.NetworkInformation;
using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Search;

// What a search saw, gathered by device. Sightings of one controller are the
// same device when:
// - they share a MAC, of any of its interfaces;
// - or, where one of them says no MAC, they share an address: two that share
//   an address under different MACs are two devices set to the same one,
//   which a person has to see;
// - or, where one says neither, as a neighbour may, they share the name, and
//   only one device goes by it.
internal static class DeviceUnion
{
    public static IReadOnlyList<IReadOnlyList<Sighting>> Gather(IReadOnlyList<Sighting> sightings)
    {
        int[] parent = [.. Enumerable.Range(0, sightings.Count)];
        Dictionary<(string, PhysicalAddress), int> byMac = [];
        for (int at = 0; at < sightings.Count; at++)
        {
            foreach (PhysicalAddress mac in Macs(sightings[at].Device))
            {
                Join(parent, byMac, (sightings[at].Device.Controller, mac), at);
            }
        }

        JoinByAddress(sightings, parent);
        JoinByName(sightings, parent);

        return [.. Enumerable.Range(0, sightings.Count)
            .GroupBy(at => Root(parent, at))
            .Select(group => (IReadOnlyList<Sighting>)[.. group.Select(at => sightings[at])])];
    }

    // Its MACs that name an interface: none of zeros and none of a group,
    // which any number of devices could say.
    public static IEnumerable<PhysicalAddress> Macs(FoundDevice device) =>
        device.OtherMacs.Prepend(device.Mac)
            .OfType<PhysicalAddress>()
            .Where(mac => mac.GetAddressBytes() is [var first, ..] bytes && (first & 1) == 0 && bytes.Any(each => each != 0));

    // The sightings that say a MAC take the address first, so one without is
    // theirs whichever came before.
    private static void JoinByAddress(IReadOnlyList<Sighting> sightings, int[] parent)
    {
        Dictionary<(string, IPAddress), int> byAddress = [];
        for (int at = 0; at < sightings.Count; at++)
        {
            if (sightings[at].Device is { Address: { } address } device && Macs(device).Any())
            {
                byAddress.TryAdd((device.Controller, address), at);
            }
        }

        for (int at = 0; at < sightings.Count; at++)
        {
            if (sightings[at].Device is { Address: { } address } device && !Macs(device).Any())
            {
                Join(parent, byAddress, (device.Controller, address), at);
            }
        }
    }

    private static void JoinByName(IReadOnlyList<Sighting> sightings, int[] parent)
    {
        Dictionary<(string, string), int?> named = [];
        for (int at = 0; at < sightings.Count; at++)
        {
            if (Named(sightings[at].Device) is { } key && !SaysOnlyItsName(sightings[at].Device))
            {
                int root = Root(parent, at);
                named[key] = named.TryGetValue(key, out int? known) && known != root ? null : root;
            }
        }

        Dictionary<(string, string), int> alone = [];
        for (int at = 0; at < sightings.Count; at++)
        {
            if (Named(sightings[at].Device) is not { } key || !SaysOnlyItsName(sightings[at].Device))
            {
                continue;
            }

            if (named.GetValueOrDefault(key) is { } one)
            {
                Unite(parent, one, at);
            }
            else
            {
                Join(parent, alone, key, at);
            }
        }
    }

    private static (string, string)? Named(FoundDevice device) =>
        device.Name is { Length: > 0 } name ? (device.Controller, name.ToUpperInvariant()) : null;

    private static bool SaysOnlyItsName(FoundDevice device) => device.Address is null && !Macs(device).Any();

    private static void Join<TKey>(int[] parent, Dictionary<TKey, int> first, TKey key, int at) where TKey : notnull
    {
        if (!first.TryAdd(key, at))
        {
            Unite(parent, first[key], at);
        }
    }

    // The earlier stays the root, so devices keep the order they were first
    // seen in.
    private static void Unite(int[] parent, int one, int other)
    {
        (one, other) = (Root(parent, one), Root(parent, other));
        parent[Math.Max(one, other)] = Math.Min(one, other);
    }

    private static int Root(int[] parent, int at)
    {
        while (parent[at] != at)
        {
            at = parent[at] = parent[parent[at]];
        }

        return at;
    }
}
