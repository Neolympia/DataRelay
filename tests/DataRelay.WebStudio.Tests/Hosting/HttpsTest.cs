using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Hosting;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

// The studio as other computers see it: HTTPS only, with the certificate it
// was given. The network side listens on loopback here, on a port of its
// own, so the test needs no network.
public sealed class HttpsTest : IAsyncLifetime
{
    private readonly string _directory = Directory.CreateTempSubdirectory("datarelay-https-host-").FullName;
    private readonly List<StudioHost> _hosts = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    // Asked to listen on the network, the studio answers there over HTTPS
    // only, with the certificate it was given or made, which a client can
    // check by its fingerprint.
    [Fact]
    public async Task OnTheNetwork_TheStudioAnswersOverHttpsWithItsCertificate()
    {
        (StudioHost host, HttpsCertificate certificate) = await StartAsync(provided: false);

        HttpResponseMessage response = await host.NewHttpsClient(certificate.Certificate.Thumbprint).GetAsync("/api/access", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // A browser never sends a Secure cookie over plain HTTP, so a session
    // opened over HTTPS cannot be read off the wire later.
    [Fact]
    public async Task ASessionOpenedOverHttps_HasASecureCookie()
    {
        (StudioHost host, HttpsCertificate certificate) = await StartAsync(provided: false);

        HttpResponseMessage response = await StudioHost.PostAsync(
            host.NewHttpsClient(certificate.Certificate.Thumbprint),
            "/api/access/setup",
            new { name = StudioHost.AdminName, password = StudioHost.AdminPassword });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("secure", Assert.Single(response.Headers.GetValues("Set-Cookie")), StringComparison.OrdinalIgnoreCase);
    }

    // With a certificate the browsers trust, they are told to come back
    // over HTTPS only, for a year: the framework's default of thirty days
    // lets a browser forget it between two visits a month apart. With
    // DataRelay's own, that would take away the way past the warning, so
    // they are not.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BrowsersAreToldToStayOnHttps_OnlyWithAProvidedCertificate(bool provided)
    {
        (StudioHost host, HttpsCertificate certificate) = await StartAsync(provided);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/access");

        // Loopback names are exempt from HSTS; this is how a browser elsewhere
        // on the plant network would name the machine.
        request.Headers.Host = "datarelay.plant.example";

        HttpResponseMessage response = await host.NewHttpsClient(certificate.Certificate.Thumbprint).SendAsync(request, Ct);

        string? hsts = response.Headers.TryGetValues("Strict-Transport-Security", out IEnumerable<string>? values) ? string.Join(", ", values) : null;
        Assert.Equal(provided ? "max-age=31536000" : null, hsts);
    }

    // Opening the network does not close the plain HTTP address on this
    // machine, which nobody in between can read.
    [Fact]
    public async Task OnThisMachine_PlainHttpStillAnswers()
    {
        (StudioHost host, _) = await StartAsync(provided: false);

        Assert.Equal(HttpStatusCode.OK, (await host.NewClient().GetAsync("/api/access", Ct)).StatusCode);
    }

    // Plain HTTP is opened on loopback only, even when ASPNETCORE_URLS asks
    // for every interface: from another computer the plain port refuses the
    // connection. Otherwise a variable left in the environment would put
    // passwords on the network in clear. The variable is set for the whole
    // process while the host is built; other tests' hosts are built by the
    // same StudioApp and ignore it for the same reason.
    [Fact]
    public async Task PlainHttp_ListensOnLoopbackOnly()
    {
        StudioHost host;
        string? before = Environment.GetEnvironmentVariable("ASPNETCORE_URLS");
        Environment.SetEnvironmentVariable("ASPNETCORE_URLS", "http://0.0.0.0:0;http://[::]:0");
        try
        {
            (host, _) = await StartAsync(provided: false);
        }
        finally
        {
            Environment.SetEnvironmentVariable("ASPNETCORE_URLS", before);
        }

        // The local channel aside, which is no port: a pipe or a socket.
        Uri[] plain = [.. host.Urls
            .Where(url => url.StartsWith("http:", StringComparison.Ordinal) && !url.StartsWith("http://pipe:", StringComparison.Ordinal) && !url.StartsWith("http://unix:", StringComparison.Ordinal))
            .Select(url => new Uri(url))];
        Assert.NotEmpty(plain);
        Assert.All(plain, url => Assert.True(url.IsLoopback, $"{url} is not loopback"));

        IPAddress? outward = NetworkInterface.GetAllNetworkInterfaces()
            .Where(network => network.OperationalStatus == OperationalStatus.Up && network.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(network => network.GetIPProperties().UnicastAddresses)
            .Select(unicast => unicast.Address)
            .FirstOrDefault(address => address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address));
        Assert.SkipWhen(outward is null, "This machine has no address outside loopback.");
        using var client = new TcpClient();
        await Assert.ThrowsAsync<SocketException>(() => client.ConnectAsync(outward!, plain[0].Port, Ct).AsTask());
    }

    // The network side agrees to TLS 1.2 and 1.3 and to nothing older,
    // whatever the operating system would allow; TLS 1.0 and 1.1 are broken.
    [Fact]
    public void TheNetworkSide_NamesTls12And13Only()
    {
        using var certificate = new HttpsCertificate(TestCertificates.Company(), provided: true, created: false);

#pragma warning disable CA5398 // The value under test
        Assert.Equal(SslProtocols.Tls12 | SslProtocols.Tls13, StudioApp.HttpsOptions(certificate).SslProtocols);
#pragma warning restore CA5398
    }

    // A client that speaks only TLS 1.2 is served: the oldest version the
    // studio accepts really works, so older browsers and tools still reach it.
    [Fact]
    public async Task AClientOfTls12_IsServed()
    {
        (StudioHost host, HttpsCertificate certificate) = await StartAsync(provided: false);
        var https = new Uri(host.Urls.Single(url => url.StartsWith("https:", StringComparison.Ordinal)));
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, https.Port, Ct);
        await using var tls = new SslStream(client.GetStream(), leaveInnerStreamOpen: false, (_, presented, _, _) => presented?.GetCertHashString() == certificate.Certificate.Thumbprint);

        await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = "localhost",
#pragma warning disable CA5398 // The version under test
            EnabledSslProtocols = SslProtocols.Tls12
        }, Ct);

        Assert.Equal(SslProtocols.Tls12, tls.SslProtocol);
#pragma warning restore CA5398
    }

    public async ValueTask DisposeAsync()
    {
        foreach (StudioHost host in _hosts)
        {
            await host.DisposeAsync();
        }

        Directory.Delete(_directory, recursive: true);
    }

    private async Task<(StudioHost Host, HttpsCertificate Certificate)> StartAsync(bool provided)
    {
        HttpsCertificate certificate = provided
            ? new HttpsCertificate(TestCertificates.Company(), provided: true, created: false)
            : new HttpsCertificate(
                SelfSignedCertificate.GetOrCreate(Path.Combine(_directory, Guid.NewGuid().ToString("N"), "certificate.pfx"), SelfSignedCertificate.Names.OfThisMachine(), new Secret("the data key's HTTPS password"), TimeProvider.System).Certificate,
                provided: false,
                created: true);

        var network = new HttpsEndpoint(new NetworkListening(new IPEndPoint(IPAddress.Loopback, 0)), certificate);
        StudioHost host = await StudioHost.StartAsync(network: network);
        _hosts.Add(host);
        return (host, certificate);
    }
}
