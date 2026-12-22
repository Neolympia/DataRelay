using System.Net;
using System.Net.NetworkInformation;

namespace DataRelay.Engine.Pieces;

// One of this computer's networks, as a probe listens on its cable: the
// interface by its id (NetworkInterface.Id), the address this computer has
// there, and the network that address is part of.
public sealed record ProbeLink(string Interface, PhysicalAddress Own, IPAddress Address, System.Net.IPNetwork Network);
