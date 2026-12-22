namespace DataRelay.Protocols.OpcUa;

// A PLC reached over OPC UA, the "opcUa" section of a station's "plc" part:
// its server's endpoint and the policy the session signs and encrypts with.
public sealed record OpcUaLinkConfig(string? EndpointUrl, OpcUaSecurityPolicy SecurityPolicy)
{
    public const string Section = "opcUa";
}
