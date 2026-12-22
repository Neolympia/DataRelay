namespace DataRelay.Engine.Search;

// How fast a search goes and how long it lasts, in this one place.
internal sealed record SearchPace(TimeSpan Between, int InFlight, TimeSpan Longest, TimeSpan Kept)
{
    // Plant networks hold devices an aggressive scan may put in trouble, so
    // an address begins every 40 ms, at most 25 a second, each with a few
    // small datagrams. A silent one waits about a second, so 32 in flight
    // keep that rate without ever adding to it. The largest local network a
    // search goes through takes under a minute; the longest search is several
    // such networks and ranges, and past it one would be an orphan nobody is
    // waiting for. Results stay long enough to open the window again, or for
    // another person to, without a second search, and not so long that a PLC
    // switched on meanwhile seems missing.
    public static SearchPace Usual { get; } = new(TimeSpan.FromMilliseconds(40), 32, TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(5));
}
