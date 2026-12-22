using DataRelay.Engine.Pieces;

namespace DataRelay.Protocols.OpcUa;

// A PLC reached over OPC UA: an opc.tcp endpoint, and a policy that signs and
// encrypts.
internal sealed record OpcUaConnection(Uri Endpoint, OpcUaSecurityPolicy SecurityPolicy) : PlcConnection
{
    public override string Address => Endpoint.OriginalString;

    // The machine alone too: the stack's messages quote it without the
    // endpoint around it.
    public override IReadOnlyList<string> Names => [Address, Endpoint.Host];
}
