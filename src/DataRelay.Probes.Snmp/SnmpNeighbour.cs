using System.Net;
using System.Net.NetworkInformation;

namespace DataRelay.Probes.Snmp;

// A device an agent's LLDP table lists: what it says of itself, the number
// of the agent's port it was seen on, its IPv4 management address and its
// MAC when it gave them.
internal sealed record SnmpNeighbour(SnmpSystem System, string LocalPort, IPAddress? Address, PhysicalAddress? Mac);
