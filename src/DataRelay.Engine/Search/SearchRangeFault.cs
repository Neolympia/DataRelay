namespace DataRelay.Engine.Search;

// Why two texts are no range to search.
public enum SearchRangeFault
{
    None,

    // Not an IPv4 address written in full, or one no device on a network
    // has: loopback, multicast.
    NotADevicesAddress,

    // The last address comes before the first.
    Backwards,

    // More than SearchRange.MostAddresses.
    TooLong,
}
