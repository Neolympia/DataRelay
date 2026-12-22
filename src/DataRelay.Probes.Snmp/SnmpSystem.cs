namespace DataRelay.Probes.Snmp;

// What a device says of itself over SNMP: an agent at an address, or a
// neighbour as an agent's LLDP table lists it. Description is its sysDescr
// (or LLDP's system description), Name its sysName, null when empty.
// Interface is the description of the interface at the address asked (its
// ifDescr), null for a neighbour or when the agent does not say. Ports are
// its LLDP ports: all of an agent's, the one a neighbour was seen through.
public sealed record SnmpSystem(string? Description, string? Name, string? Interface, IReadOnlyList<SnmpPort> Ports)
{
    // The ports compared by content: a record compares a list by reference.
    public bool Equals(SnmpSystem? other) =>
        other is not null && (Description, Name, Interface) == (other.Description, other.Name, other.Interface) && Ports.SequenceEqual(other.Ports);

    public override int GetHashCode() => HashCode.Combine(Description, Name, Interface);
}
