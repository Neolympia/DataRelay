using System.Net;
using System.Net.Sockets;
using DataRelay.Protocols.OpcUa;
using Xunit;

namespace DataRelay.Engine.SmokeTests;

// Knocking at an address as the search of devices does, on the bench PLC's
// server and beside it.
public sealed class PlcKnockTest(S7PlcFixture plc) : IClassFixture<S7PlcFixture>
{
    // The PLC's server answers a knock at its address on the registered
    // port, from a client that does not trust it: listing endpoints needs
    // neither a session nor a certificate accepted. Risk: a search that sees
    // a PLC only once its certificate is trusted, or that opens a session
    // on every address it asks.
    [Fact]
    public async Task Knock_AtThePlcsAddress_IsAnsweredOnTheRegisteredPort()
    {
        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;
        var knock = new OpcUaKnock(await plc.CreateClientAsync(trustServer: false, ct));
        IPAddress address = (await Dns.GetHostAddressesAsync(new Uri(plc.EndpointUrl).DnsSafeHost, ct))[0];

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(knock.Wait);
        Assert.Equal(4840, (await knock.KnockAsync(address.ToString(), limit.Token))?.Port);
    }

    // An address the system will not even try, one that names no computer or
    // a host longer than any name, is no answer, like one where nothing
    // listens. Risk: a typing mistake in a new station's address answered as
    // a fault of DataRelay's, with the address written in the process log.
    [Theory]
    [InlineData("0.0.0.0")]
    [InlineData("LongHost")]
    public async Task Knock_AtAnAddressNothingCanBeAt_IsNoAnswer(string address)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var knock = new OpcUaKnock(await plc.CreateClientAsync(trustServer: false, ct));

        string asked = address == "LongHost" ? string.Join('.', Enumerable.Repeat(new string('a', 60), 5)) : address;

        Assert.Null(await knock.KnockAsync(asked, ct));
    }

    // A port that takes the connection but speaks no OPC UA is no answer,
    // and the knock comes back on its own, about when its wait is over.
    // Tried with a listener on the registered port of a loopback address,
    // whose connections the system completes and nothing ever answers. Risk:
    // every open port 4840 taken for a PLC, or a search held up by an address
    // that never answers in OPC UA.
    [Fact]
    public async Task Knock_AtAPortThatSpeaksNoOpcUa_IsNoAnswer()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var address = IPAddress.Parse("127.0.0.42");
        using var listener = new TcpListener(address, 4840);
        listener.Start();

        var knock = new OpcUaKnock(await plc.CreateClientAsync(trustServer: false, ct));

        // The first knock of the process also loads the library's code, which
        // takes seconds while every test project runs: it is not the one held
        // to the wait.
        foreach (TimeSpan most in new[] { TimeSpan.FromSeconds(30), knock.Wait * 2 })
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(most);
            Assert.Null(await knock.KnockAsync(address.ToString(), limit.Token));
        }
    }
}
