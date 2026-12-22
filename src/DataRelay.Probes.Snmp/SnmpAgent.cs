using System.Net.NetworkInformation;

namespace DataRelay.Probes.Snmp;

// What one agent said: itself, the MAC of the interface at the address
// asked (null when it did not say which that is) and those of all its
// interfaces and ports, its LLDP ports by their number, and the neighbours
// its LLDP table lists.
internal sealed record SnmpAgent(
    SnmpSystem System,
    PhysicalAddress? Mac,
    IReadOnlyList<PhysicalAddress> Macs,
    IReadOnlyDictionary<string, SnmpPort> Ports,
    IReadOnlyList<SnmpNeighbour> Neighbours);
