using System.Net;
using System.Net.NetworkInformation;

namespace DataRelay.Engine.Search;

// The MAC this computer's system knows for each address it reached on its
// own networks, as far as it lists them: none on a system that does not.
internal interface IMacTable
{
    IReadOnlyList<(IPAddress Address, PhysicalAddress Mac)> Read();
}
