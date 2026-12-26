using System.Net;
using System.Net.Http.Headers;
using System.Text;
using DataRelay.WebStudio.Hosting;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

// Plain HTTP is answered only within this machine; from outside, only HTTPS
// is. The tests' requests all leave from this machine, so a remote client
// is one a proxy speaks for.
public sealed class PlainHttpFromOutsideTest
{
    private static readonly TrustedProxies ThisMachine = TrustedProxies.Parse("127.0.0.1", out _)!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // A trusted proxy that took the password from its client over plain HTTP
    // says so, and the password is refused: it has already crossed the
    // network in clear, and accepting it would make that look normal.
    [Fact]
    public async Task ARemoteClientOverPlainHttp_BehindATrustedProxy_IsRefused()
    {
        await using StudioHost host = await StudioHost.StartAsync(proxies: ThisMachine);
        await host.AdminAsync();

        HttpResponseMessage response = await SignInAsync(host.NewClient(), forwardedFor: "192.168.1.50", forwardedProto: "http");

        await AssertNotEncryptedAsync(response);
    }

    // A remote client that a trusted proxy served over HTTPS signs in:
    // the refusal is about how the password travelled, and turning away an
    // encrypted one would shut out every proxy set up correctly.
    [Fact]
    public async Task ARemoteClientOverHttps_BehindATrustedProxy_SignsIn()
    {
        await using StudioHost host = await StudioHost.StartAsync(proxies: ThisMachine);
        await host.AdminAsync();

        HttpResponseMessage response = await SignInAsync(host.NewClient(), forwardedFor: "192.168.1.50", forwardedProto: "https");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // A proxy that says nothing about the scheme is taken at the connection
    // it made: plain HTTP to this machine, for a client elsewhere.
    [Fact]
    public async Task ARemoteClient_BehindATrustedProxyThatNamesNoScheme_IsRefused()
    {
        await using StudioHost host = await StudioHost.StartAsync(proxies: ThisMachine);
        await host.AdminAsync();

        HttpResponseMessage response = await SignInAsync(host.NewClient(), forwardedFor: "192.168.1.50");

        await AssertNotEncryptedAsync(response);
    }

    // A request forwarded by a proxy nobody declared could come from
    // anywhere, though it reaches the loopback port: over plain HTTP it is
    // refused, over HTTPS it is not.
    [Fact]
    public async Task ThroughAnUndeclaredProxy_OnlyHttpsCarriesAPassword()
    {
        await using StudioHost host = await StudioHost.StartAsync(https: true);
        await host.AdminAsync();

        HttpResponseMessage plain = await SignInAsync(host.NewClient(), forwardedFor: "192.168.1.50");
        HttpResponseMessage encrypted = await SignInAsync(host.NewHttpsClient(), forwardedFor: "192.168.1.50");

        await AssertNotEncryptedAsync(plain);
        Assert.Equal(HttpStatusCode.OK, encrypted.StatusCode);
    }

    // Whoever works at the machine itself still uses plain HTTP: nothing in
    // between can read it.
    [Fact]
    public async Task OnThisMachine_PlainHttpCarriesAPassword()
    {
        await using StudioHost host = await StudioHost.StartAsync(proxies: ThisMachine);
        await host.AdminAsync();

        HttpResponseMessage direct = await SignInAsync(host.NewClient());
        HttpResponseMessage forwarded = await SignInAsync(host.NewClient(), forwardedFor: "127.0.0.1", forwardedProto: "http");

        Assert.Equal(HttpStatusCode.OK, direct.StatusCode);
        Assert.Equal(HttpStatusCode.OK, forwarded.StatusCode);
    }

    // A loopback address that a trusted proxy on another computer, or a host
    // of a trusted network, wrote among the hops is not this computer: over
    // plain HTTP the request is refused as any other from outside. Tried with
    // one hop of a trusted network after it, through a proxy on this machine.
    // Risk: whoever sits at the proxy's computer, or anywhere in a trusted
    // network, taken for somebody at this one, who may make the first owner
    // without the one-time code.
    [Fact]
    public async Task ALoopbackAddressNamedByAnotherComputer_IsNotThisMachine()
    {
        await using StudioHost host = await StudioHost.StartAsync(proxies: TrustedProxies.Parse("127.0.0.1, 10.0.5.0/24", out _)!);
        await host.AdminAsync();

        HttpResponseMessage response = await SignInAsync(host.NewClient(), forwardedFor: "127.0.0.1, 10.0.5.7", forwardedProto: "http");

        await AssertNotEncryptedAsync(response);
    }

    // An API key travels in every call a system makes, on any route, so a
    // call presenting one over plain HTTP from outside this machine is
    // refused before the key is even looked up, and over HTTPS it reaches
    // the usual check. Otherwise a proxy serving HTTP would put the key on
    // the network on every request.
    [Fact]
    public async Task AnApiKey_TravelsOnlyOverHttps()
    {
        await using StudioHost host = await StudioHost.StartAsync(proxies: ThisMachine);

        HttpResponseMessage plain = await StateAsync(host.NewClient(), "http");
        HttpResponseMessage encrypted = await StateAsync(host.NewClient(), "https");

        await AssertNotEncryptedAsync(plain);
        Assert.Equal(HttpStatusCode.Unauthorized, encrypted.StatusCode);
    }

    // The refusal comes before the body is read, so a body nobody could
    // read is refused for its transport, not for its content; otherwise the
    // password would have been handled before the answer was no.
    [Fact]
    public async Task TheRefusal_ComesBeforeTheBodyIsRead()
    {
        await using StudioHost host = await StudioHost.StartAsync(proxies: ThisMachine);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/access/sign-in")
        {
            Content = new StringContent("{ not json", Encoding.UTF8, "application/json")
        };
        request.Headers.Add("X-Forwarded-For", "192.168.1.50");

        HttpResponseMessage response = await host.NewClient().SendAsync(request, Ct);

        await AssertNotEncryptedAsync(response);
    }

    // Every request over plain HTTP from outside this machine is refused,
    // not only those that carry a password: the page that asks for one,
    // its files and the fallback route a browser lands on get a page
    // without anything to type into or run, and the API and the live
    // channel get the API's refusal. Otherwise a browser behind a proxy
    // serving HTTP would be shown the sign-in form, and the password typed
    // into it would cross the network before any answer could say no.
    [Fact]
    public async Task EveryRequestFromOutsideOverPlainHttp_IsRefused()
    {
        await using StudioHost host = await StudioHost.StartAsync(proxies: ThisMachine);

        foreach (string path in Pages)
        {
            HttpResponseMessage response = await SendAsync(host.NewClient(), HttpMethod.Get, path, forwardedProto: "http");
            string body = await response.Content.ReadAsStringAsync(Ct);

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
            Assert.Contains("https://", body, StringComparison.Ordinal);
            Assert.DoesNotContain("<form", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("<input", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("<script", body, StringComparison.OrdinalIgnoreCase);
        }

        await AssertNotEncryptedAsync(await SendAsync(host.NewClient(), HttpMethod.Get, "/api/state", forwardedProto: "http"));
        await AssertNotEncryptedAsync(await SendAsync(host.NewClient(), HttpMethod.Post, "/hub/live/negotiate?negotiateVersion=1", forwardedProto: "http"));
    }

    // The same page, files, API and live channel are not refused from this
    // machine over plain HTTP, nor from outside over HTTPS: the rule is
    // about the network a request crossed, and refusing more would shut out
    // the person at the machine and every proxy set up correctly. The page
    // itself is not built into the tests' studio, so here it answers that
    // it has no such file; the browser tests open it on loopback.
    [Fact]
    public async Task FromThisMachineOrOverHttps_NothingIsRefused()
    {
        await using StudioHost host = await StudioHost.StartAsync(proxies: ThisMachine);

        foreach (string? forwardedProto in new[] { null, "https" })
        {
            string? forwardedFor = forwardedProto is null ? null : "192.168.1.50";
            foreach (string path in Pages)
            {
                await AssertNotRefusedAsync(await SendAsync(host.NewClient(), HttpMethod.Get, path, forwardedFor, forwardedProto));
            }

            Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(host.NewClient(), HttpMethod.Get, "/api/state", forwardedFor, forwardedProto)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(host.NewClient(), HttpMethod.Post, "/hub/live/negotiate?negotiateVersion=1", forwardedFor, forwardedProto)).StatusCode);
        }
    }

    // The page, a file of its own and a route only the page knows, which
    // the fallback answers with the page.
    private static readonly string[] Pages = ["/", "/index.html", "/assets/index.js", "/stations"];

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, string? forwardedFor = "192.168.1.50", string? forwardedProto = null)
    {
        using var request = new HttpRequestMessage(method, path);
        StudioHost.Forward(request, forwardedFor, forwardedProto);
        return await client.SendAsync(request, Ct);
    }

    private static async Task AssertNotRefusedAsync(HttpResponseMessage response)
    {
        Assert.NotEqual(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain("https://", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    private static async Task<HttpResponseMessage> StateAsync(HttpClient client, string forwardedProto)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/state");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "drk_000000000000_nothing");
        StudioHost.Forward(request, "192.168.1.50", forwardedProto);
        return await client.SendAsync(request, Ct);
    }

    private static Task<HttpResponseMessage> SignInAsync(HttpClient client, string? forwardedFor = null, string? forwardedProto = null) =>
        StudioHost.PostAsync(client, "/api/access/sign-in", new { name = StudioHost.AdminName, password = StudioHost.AdminPassword }, forwardedFor, forwardedProto);

    private static async Task AssertNotEncryptedAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("access.notEncrypted", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }
}
