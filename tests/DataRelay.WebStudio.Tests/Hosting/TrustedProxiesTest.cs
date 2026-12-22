using System.Net;
using DataRelay.WebStudio.Hosting;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

public sealed class TrustedProxiesTest
{
    // When no proxy is listed, none is trusted and there is no error.
    // Trusting a proxy is something the installer must ask for, because it
    // lets a header decide who a client is.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Nothing_TrustsNobody(string? text)
    {
        TrustedProxies? proxies = TrustedProxies.Parse(text, out string? error);

        Assert.Null(error);
        Assert.False(proxies!.Any);
    }

    public static TheoryData<int, string, bool> Matches => new()
    {
        { 0, "127.0.0.1", true }, { 0, "127.0.0.2", false }, { 0, "127.0.0.0", false }, { 0, "10.0.5.1", false },
        { 1, "10.0.5.0", true }, { 1, "10.0.5.1", true }, { 1, "10.0.5.200", true }, { 1, "10.0.5.255", true },
        { 1, "10.0.4.255", false }, { 1, "10.0.6.0", false }, { 1, "10.0.6.1", false }, { 1, "10.0.4.0", false },
        { 1, "10.1.5.1", false }, { 1, "11.0.5.1", false }, { 1, "9.0.5.1", false }, { 1, "127.0.0.1", false },
        { 2, "::1", true }, { 2, "::2", false }, { 2, "::", false },
    };

    // Single addresses and networks (IPv4 or IPv6, separated by commas or
    // spaces) are all accepted and match exactly the addresses they name: a
    // single address only itself, a network every address inside it and none
    // just below its first address or just above its last. A network that
    // matched too much would trust machines it should not.
    [Theory]
    [MemberData(nameof(Matches))]
    public void AddressesAndNetworks_AreBothAccepted(int entry, string address, bool trusted)
    {
        TrustedProxies proxies = TrustedProxies.Parse("127.0.0.1, 10.0.5.0/24 ::1", out _)!;

        Assert.Equal(3, proxies.Networks.Count);
        Assert.Equal(trusted, proxies.Networks[entry].Contains(IPAddress.Parse(address)));
    }

    // A security setting half understood is worse than one refused.
    [Fact]
    public void AWrongEntry_IsRefusedByName()
    {
        TrustedProxies? proxies = TrustedProxies.Parse("127.0.0.1, proxy.local", out string? error);

        Assert.Null(proxies);
        Assert.Contains("'proxy.local'", error, StringComparison.Ordinal);
    }
}
