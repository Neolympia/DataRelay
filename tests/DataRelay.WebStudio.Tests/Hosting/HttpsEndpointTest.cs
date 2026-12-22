using System.Net;
using DataRelay.WebStudio.Hosting;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

public sealed class HttpsEndpointTest
{
    // The address printed for other computers names the machine when the
    // studio listens on every interface, IPv6's or IPv4's, and is the
    // address itself when it listens on one. "[::]" or "0.0.0.0" printed
    // instead is nowhere a browser can go, and a person given it cannot
    // reach the studio.
    [Theory]
    [InlineData("::", 5443, null)]
    [InlineData("0.0.0.0", 5443, null)]
    [InlineData("10.0.5.12", 5443, "https://10.0.5.12:5443")]
    [InlineData("fd00::12", 6443, "https://[fd00::12]:6443")]
    public void TheUrl_IsWhereABrowserCanGo(string address, int port, string? url)
    {
        using HttpsCertificate certificate = HttpsCertificate.Temporary(TimeProvider.System);

        var endpoint = new HttpsEndpoint(new NetworkListening(new IPEndPoint(IPAddress.Parse(address), port)), certificate);

        Assert.Equal(url ?? $"https://{Environment.MachineName}:{port}", endpoint.Url);
    }
}
