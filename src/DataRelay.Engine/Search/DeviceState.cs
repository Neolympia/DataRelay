namespace DataRelay.Engine.Search;

// Whether a station can be made for a device, and why not.
public enum DeviceState
{
    // A protocol that speaks to its controller answered.
    Ready,

    // A station already reaches one of its addresses.
    Used,

    // It has no address.
    NoAddress,

    // Its addresses are in none of this computer's networks nor in a range
    // asked for, so nobody asked whether a protocol answers there.
    OutsideNetworks,

    // No protocol that speaks to its controller answers at its addresses.
    ProtocolOff,

    // Its addresses were not all asked: the search is not there yet, or
    // ended before.
    Untried,
}
