using System.Net;
using DataRelay.WebStudio.Common;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace DataRelay.WebStudio.Tests.Common;

public sealed class ThisComputerTest
{
    // A request over the local channel comes from this computer, whatever
    // address it has (none), and the audit log names the channel and the
    // account at its other end in place of an address; without the account
    // where the system gives none, the channel alone. Treating the channel as
    // remote would ask the installer for the one-time code on the only way
    // into a DataRelay run with --no-web; an address of null in the log would
    // leave no trace of where a change came from.
    [Fact]
    public void TheLocalChannel_IsThisComputer_AndNamedInTheLog()
    {
        HttpContext named = Request(address: null);
        named.Features.Set(new ChannelConnection(() => @"PLANT\mario"));
        HttpContext anonymous = Request(address: null);
        anonymous.Features.Set(new ChannelConnection(() => null));

        Assert.True(ThisComputer.Asked(named));
        Assert.Equal(@"local channel, PLANT\mario", ThisComputer.Origin(named));
        Assert.True(ThisComputer.Asked(anonymous));
        Assert.Equal("local channel", ThisComputer.Origin(anonymous));
    }

    // Over loopback, IPv4 or IPv6, a request comes from this computer unless
    // a proxy marked it as forwarded (X-Forwarded-For or Forwarded), since a
    // proxy on this computer carries requests from the network; any other
    // address is not this computer, and the log keeps it as it came. Taking
    // a forwarded request as local would hand the first account, or the key
    // passwords, to whoever reaches the proxy.
    [Fact]
    public void Loopback_IsThisComputer_UnlessForwarded()
    {
        HttpContext forwardedFor = Request(IPAddress.Loopback);
        forwardedFor.Request.Headers["X-Forwarded-For"] = "192.168.1.20";
        HttpContext forwarded = Request(IPAddress.Loopback);
        forwarded.Request.Headers["Forwarded"] = "for=192.168.1.20";
        HttpContext remote = Request(IPAddress.Parse("192.168.1.20"));

        Assert.True(ThisComputer.Asked(Request(IPAddress.Loopback)));
        Assert.True(ThisComputer.Asked(Request(IPAddress.IPv6Loopback)));
        Assert.False(ThisComputer.Asked(forwardedFor));
        Assert.False(ThisComputer.Asked(forwarded));
        Assert.False(ThisComputer.Asked(remote));
        Assert.False(ThisComputer.Asked(Request(address: null)));
        Assert.Equal("192.168.1.20", ThisComputer.Origin(remote));
    }

    // Where proxies are trusted, a request is of this computer only when the
    // connection and every hop it names are, before the proxy's word replaces
    // the connection's address: a proxy on another computer that reports
    // 127.0.0.1 speaks of its own. A proxy here serving a browser here still
    // counts, with or without the port it writes. Risk: whoever sits at the
    // proxy's computer taken for somebody at this one.
    [Theory]
    [InlineData("127.0.0.1", null, true)]
    [InlineData("127.0.0.1", "127.0.0.1", true)]
    [InlineData("::1", "[::1]:50123", true)]
    [InlineData("10.0.5.7", "127.0.0.1", false)]
    [InlineData("10.0.5.7", null, false)]
    [InlineData("127.0.0.1", "127.0.0.1, 10.0.5.7", false)]
    [InlineData("127.0.0.1", "unknown", false)]
    public async Task ThroughATrustedProxy_EveryHopHasToBeThisComputer(string connection, string? hops, bool local)
    {
        DefaultHttpContext context = Request(IPAddress.Parse(connection));
        if (hops is not null)
        {
            context.Request.Headers["X-Forwarded-For"] = hops;
        }

        await ThisComputer.MarkElsewhereAsync(context, () =>
        {
            // As the framework leaves the request once every hop is trusted.
            context.Connection.RemoteIpAddress = IPAddress.Loopback;
            context.Request.Headers.Remove("X-Forwarded-For");
            return Task.CompletedTask;
        });

        Assert.Equal(local, ThisComputer.Asked(context));
    }

    // Over loopback a request comes from this computer only when it was sent
    // to localhost or to a loopback address, whatever the port. A page of
    // another site can point its own name at 127.0.0.1, and the browser of
    // somebody at this computer then sends its requests here with any header
    // the page likes: taken as local, they would make that site the owner of
    // an installation without accounts. The name it was reached by gives it
    // away. Tried with names that contain the right ones, too.
    [Theory]
    [InlineData("localhost", true)]
    [InlineData("LOCALHOST:5100", true)]
    [InlineData("127.0.0.1:5100", true)]
    [InlineData("[::1]:5100", true)]
    [InlineData("plant.example:5100", false)]
    [InlineData("localhost.plant.example", false)]
    [InlineData("127.0.0.1.plant.example", false)]
    [InlineData("192.168.1.20:5100", false)]
    [InlineData("", false)]
    public void Loopback_IsThisComputer_OnlyWhenTheHostNamesIt(string host, bool local)
    {
        Assert.Equal(local, ThisComputer.Asked(Request(IPAddress.Loopback, host)));
    }

    private static DefaultHttpContext Request(IPAddress? address, string host = "localhost")
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = address;
        context.Request.Host = new HostString(host);
        return context;
    }
}
