namespace DataRelay.Protocols.OpcUa;

// The codes of an "opcUa" section, the protocol's own, listed in the catalog
// (OpcUaProtocol.Codes) so the page's texts are held to them with the rest.
// Each is a key the page translates, with its English text in
// web/src/i18n/en.ts; one code per sentence.
internal static class OpcUaCodes
{
    public const string SecurityPolicyNone = "config.station.securityPolicyNone";
    public const string EndpointMissing = "config.station.endpointMissing";
    public const string EndpointNotAbsolute = "config.station.endpointNotAbsolute";
    public const string EndpointScheme = "config.station.endpointScheme";
    public const string EndpointHost = "config.station.endpointHost";
    public const string EndpointZone = "config.station.endpointZone";
}
