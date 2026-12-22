using DataRelay.Controllers.Siemens;
using Opc.Ua;

namespace DataRelay.Protocols.OpcUa.Siemens;

// Where an S7-1500's server keeps the tags a Siemens station names: under
// the address with every name in quotes (SiemensAddress.NodeName). The
// namespace is the one Siemens documents for that server and tells a reader
// nothing, so a station leaves it out and it is added here, at the border. It
// goes by URI, since its index differs from server to server.
internal static class SiemensNodes
{
    public const string Namespace = "http://www.siemens.com/simatic-s7-opcua";

    public static ExpandedNodeId Of(string address) => new(SiemensAddress.NodeName(address), 0, Namespace, 0);

    // A node as a station writes it; one outside that form, which no station
    // can name, is shown in full.
    public static string TextOf(NodeId node, NamespaceTable namespaces)
    {
        ArgumentNullException.ThrowIfNull(namespaces);

        return node.TryGetValue(out string name)
            && namespaces.GetString(node.NamespaceIndex) == Namespace
            && SiemensAddress.OfNodeName(name) is { } address
            ? address
            : node.ToString();
    }
}
