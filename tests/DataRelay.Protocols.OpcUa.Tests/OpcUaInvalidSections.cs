namespace DataRelay.Protocols.OpcUa.Tests;

// "opcUa" sections wrong in every way the protocol checks, as a person could
// write them: between them they make every code the protocol lists, and the
// section refused as unreadable.
public static class OpcUaInvalidSections
{
    public static IReadOnlyList<string> All { get; } =
    [
        """{}""",
        """{"endpointUrl":"not a url","securityPolicy":"Basic256Sha256"}""",
        """{"endpointUrl":"http://h","securityPolicy":"None"}""",
        """{"endpointUrl":"opc.tcp://[fe80::1%eth0]:4840","securityPolicy":"Basic256Sha256"}""",
        """{"endpointUrl":"opc.tcp:///press","securityPolicy":"Basic256Sha256"}""",
        """{"endpointUrl":"opc.tcp://h:4840","securityPolicy":"Basic128"}""",
        """{"endpointUrl":"opc.tcp://h:4840","securityPolicy":1}""",
        """{"endpointUrl":"opc.tcp://h:4840","securityPolicy":"Basic256Sha256, Aes128Sha256RsaOaep"}""",
        """{"endpointUrl":"opc.tcp://h:4840","securityPolicy":"Basic256Sha256","port":4840}""",
        """null"""
    ];
}
