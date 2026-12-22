using System.Net;
using System.Net.NetworkInformation;

namespace DataRelay.Probes.Profinet;

// One device's answer to an Identify: who it says it is, the MAC it answered
// from, and its address, null when it has none.
internal sealed record DcpAnswer(ProfinetDevice Device, PhysicalAddress Mac, IPAddress? Address);
