using ModelContextProtocol.Client;

namespace DataRelay.WebStudio.Tests.Mcp;

// The transport of the SDK's own client to the studio's /mcp, over the keyed
// client given.
internal static class McpConnection
{
    public static HttpClientTransport Transport(HttpClient keyed) =>
        new(
            new HttpClientTransportOptions { Endpoint = new Uri(keyed.BaseAddress!, "/mcp"), TransportMode = HttpTransportMode.StreamableHttp },
            keyed,
            ownsHttpClient: false);
}
