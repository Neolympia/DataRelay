using System.Net;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Hosting;
using Microsoft.AspNetCore.Builder;

namespace DataRelay.WebStudio.Tests.Hosting;

// The network side of a key's page as KeyPages opens it: HTTPS on a port of
// its own under a certificate made for this start, and a client that trusts
// exactly that certificate, as a person comparing the fingerprint would.
public sealed class KeyPageNetwork : IDisposable
{
    private readonly List<HttpClient> _clients = [];

    public HttpsEndpoint Endpoint { get; } = new(
        new NetworkListening(new IPEndPoint(IPAddress.Loopback, 0)),
        HttpsCertificate.Temporary(TimeProvider.System));

    public HttpClient HttpsClient(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        string thumbprint = Endpoint.Certificate.Certificate.Thumbprint;
#pragma warning disable CA2000 // The client disposes its handler, and Dispose disposes the client
        var handler = new HttpClientHandler
#pragma warning restore CA2000
        {
            ServerCertificateCustomValidationCallback = (_, certificate, _, _) => certificate?.Thumbprint == thumbprint
        };
        var client = new HttpClient(handler) { BaseAddress = new Uri(app.Urls.Single(url => url.StartsWith("https:", StringComparison.Ordinal))) };
        client.DefaultRequestHeaders.Add(StudioRequestsOnly.Header, "1");
        _clients.Add(client);
        return client;
    }

    // The network's port spoken to in plain HTTP, which must never answer.
    public HttpClient PlainClient(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var https = new Uri(app.Urls.Single(url => url.StartsWith("https:", StringComparison.Ordinal)));
        var client = new HttpClient { BaseAddress = new UriBuilder(https) { Scheme = "http" }.Uri };
        _clients.Add(client);
        return client;
    }

    public void Dispose()
    {
        foreach (HttpClient client in _clients)
        {
            client.Dispose();
        }

        Endpoint.Certificate.Dispose();
    }
}
