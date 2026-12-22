namespace DataRelay.Probes.Snmp;

// A port as LLDP names it (LLDP-MIB): its id, which a PROFINET device writes
// as "port-001.<name of station>", and its description, null when it has
// none.
public sealed record SnmpPort(string Id, string? Description);
