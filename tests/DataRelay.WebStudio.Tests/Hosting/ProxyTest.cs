using System.Net;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Hosting;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

// Where a request came from, when there may be a reverse proxy in between.
// The tests' requests all leave from this machine, so this machine plays
// the proxy.
public sealed class ProxyTest
{
    private static readonly TrustedProxies ThisMachine = TrustedProxies.Parse("127.0.0.1", out _)!;
    private static readonly TrustedProxies SomewhereElse = TrustedProxies.Parse("10.20.0.0/16", out _)!;

    // Without a trusted proxy the header is ignored, so inventing a new
    // address for every guess gets the guesser nowhere. Such a request is
    // let through only over HTTPS, so that is where it is sent.
    [Fact]
    public async Task WithoutATrustedProxy_AForgedAddressDoesNotEscapeTheLock()
    {
        await using StudioHost host = await StudioHost.StartAsync(https: true);
        await host.AdminAsync();

        HttpResponseMessage last = await GuessAsync(host.NewHttpsClient, SignInThrottle.AllowedForNameFromAddress, attempt => $"10.9.9.{attempt}");

        Assert.Equal(HttpStatusCode.TooManyRequests, last.StatusCode);
    }

    // The framework's own defaults would trust this machine; they are
    // cleared, so only what is listed counts. The guesses go over HTTPS,
    // the only way an undeclared proxy's request reaches a password.
    [Fact]
    public async Task AProxyNotListed_IsNotBelieved_EvenOnThisMachine()
    {
        await using StudioHost host = await StudioHost.StartAsync(proxies: SomewhereElse, https: true);
        await host.AdminAsync();

        HttpResponseMessage last = await GuessAsync(host.NewHttpsClient, SignInThrottle.AllowedForNameFromAddress, attempt => $"10.9.9.{attempt}");

        Assert.Equal(HttpStatusCode.TooManyRequests, last.StatusCode);
    }

    // The framework's own default also trusts the IPv6 loopback as a proxy;
    // it is cleared as well, so a request that comes from ::1 and says it was
    // forwarded for other addresses is not believed when other proxies are
    // listed and ::1 is not: the guesses, each forwarded for an address of
    // its own, still add up as coming from one address. They go over
    // HTTPS, the only way an undeclared proxy's request reaches a password.
    // Skipped where the system has no IPv6.
    [Fact]
    public async Task AProxyNotListed_IsNotBelieved_OnTheIpv6Loopback()
    {
        Assert.SkipUnless(System.Net.Sockets.Socket.OSSupportsIPv6, "This system has no IPv6.");
        await using StudioHost host = await StudioHost.StartAsync(proxies: SomewhereElse, https: true, ipv6Loopback: true);
        await host.AdminAsync();

        HttpResponseMessage last = await GuessAsync(host.NewHttpsClient, SignInThrottle.AllowedForNameFromAddress, attempt => $"10.9.9.{attempt}");

        Assert.Equal(HttpStatusCode.TooManyRequests, last.StatusCode);
    }

    // Behind a trusted proxy each browser is counted by its own address: the
    // guesser is shut out, a colleague behind the same proxy is not.
    [Fact]
    public async Task BehindATrustedProxy_EachClientIsCountedByItsOwnAddress()
    {
        await using StudioHost host = await StudioHost.StartAsync(proxies: ThisMachine);
        await host.AdminAsync();

        HttpResponseMessage guesser = await GuessAsync(host.NewClient, SignInThrottle.AllowedForNameFromAddress, _ => "10.9.9.9");
        HttpResponseMessage colleague = await StudioHost.PostAsync(
            host.NewClient(), "/api/access/sign-in", new { name = StudioHost.AdminName, password = StudioHost.AdminPassword }, forwardedFor: "10.9.9.10", forwardedProto: "https");

        Assert.Equal(HttpStatusCode.TooManyRequests, guesser.StatusCode);
        Assert.Equal(HttpStatusCode.OK, colleague.StatusCode);
    }

    // Behind a proxy on this machine every request would look local, and the
    // first account would need no code; a forwarded request always does.
    // It is sent over HTTPS, so the code is what refuses it.
    [Fact]
    public async Task FirstAccount_ThroughAnUndeclaredProxy_NeedsTheCode()
    {
        await using StudioHost host = await StudioHost.StartAsync(https: true);

        HttpResponseMessage response = await StudioHost.PostAsync(
            host.NewHttpsClient(), "/api/access/setup", new { name = "Admin", password = StudioHost.AdminPassword }, forwardedFor: "192.168.1.50");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("access.setupNeedsCode", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.True(host.Users.IsEmpty);
    }

    // A request forwarded by a trusted proxy is judged by the client's
    // address, not the proxy's, so the first account needs the code even
    // though the proxy runs on this machine. Otherwise any remote visitor
    // could create the most powerful account.
    [Fact]
    public async Task FirstAccount_FromAClientBehindATrustedProxy_NeedsTheCode()
    {
        await using StudioHost host = await StudioHost.StartAsync(proxies: ThisMachine);

        HttpResponseMessage response = await StudioHost.PostAsync(
            host.NewClient(), "/api/access/setup", new { name = "Admin", password = StudioHost.AdminPassword }, forwardedFor: "192.168.1.50", forwardedProto: "https");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("access.setupNeedsCode", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // The guesses say they were forwarded as HTTPS, which is believed only
    // from a trusted proxy; otherwise the client decides how they travel.
    private static async Task<HttpResponseMessage> GuessAsync(Func<HttpClient> client, int times, Func<int, string> address)
    {
        HttpResponseMessage last = null!;
        for (int attempt = 1; attempt <= times; attempt++)
        {
            last = await StudioHost.PostAsync(
                client(), "/api/access/sign-in", new { name = StudioHost.AdminName, password = "a wrong guess" }, forwardedFor: address(attempt), forwardedProto: "https");
        }

        return last;
    }
}
