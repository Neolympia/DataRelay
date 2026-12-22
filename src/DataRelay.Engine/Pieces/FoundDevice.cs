using System.Net;
using System.Net.NetworkInformation;

namespace DataRelay.Engine.Pieces;

// A device a probe found, as the bridge of its controller read it: whatever
// the device did not say is null. Controller is its name in the catalog.
// Name is the one the device goes by on its network, Model the maker's name
// for it and OrderNumber its code in the maker's catalogue. Mac is the one
// of the interface at Address. A device seen only as another's neighbour
// says whose (NeighbourOf, that one's name or address) and on which of that
// one's ports (NeighbourPort).
public sealed record FoundDevice(
    string Controller,
    string? Model,
    string? OrderNumber,
    string? Firmware,
    string? Name,
    IPAddress? Address,
    PhysicalAddress? Mac,
    string? NeighbourOf = null,
    string? NeighbourPort = null)
{
    // The MACs of its other interfaces and ports, as far as it said them: a
    // PLC reached at two interfaces, or seen once on the cable and once at an
    // address, is one device, told as such by a MAC the two share.
    public IReadOnlyList<PhysicalAddress> OtherMacs { get; init; } = [];

    // The other MACs compared by content: a record compares a list by
    // reference.
    public bool Equals(FoundDevice? other) =>
        other is not null
        && (Controller, Model, OrderNumber, Firmware, Name, NeighbourOf, NeighbourPort) == (other.Controller, other.Model, other.OrderNumber, other.Firmware, other.Name, other.NeighbourOf, other.NeighbourPort)
        && Equals(Address, other.Address)
        && Equals(Mac, other.Mac)
        && OtherMacs.SequenceEqual(other.OtherMacs);

    public override int GetHashCode() => HashCode.Combine(Controller, Name, Address, Mac);
}
