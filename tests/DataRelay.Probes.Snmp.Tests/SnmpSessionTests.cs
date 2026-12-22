using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Xunit;

namespace DataRelay.Probes.Snmp.Tests;

// The requests to one agent over UDP: what counts as its answer, and what
// counts as none.
public sealed class SnmpSessionTests
{
    // An agent that keeps silent is no answer once AnswerWait has passed,
    // not an error and not a longer wait. Risk: a search that hangs, or
    // fails, on every address where nothing listens.
    [Fact]
    public async Task Ask_IsNoAnswer_WhenTheAgentKeepsSilent()
    {
        using var agent = new TestAgent(_ => []);
        using var session = new SnmpSession(new IPEndPoint(IPAddress.Loopback, agent.Port), "public");
        var clock = Stopwatch.StartNew();

        SnmpResponse? answer = await session.AskAsync(BerTag.GetRequest, [Mib.SysDescr], TestContext.Current.CancellationToken);

        Assert.Null(answer);
        Assert.InRange(clock.Elapsed, SnmpSession.AnswerWait - TimeSpan.FromMilliseconds(100), SnmpSession.AnswerWait * 3);
    }

    // A port nobody listens on, which the system reports unreachable, is
    // no answer. Risk: a closed port taken for an error that stops the
    // search.
    [Fact]
    public async Task Ask_IsNoAnswer_WhenNothingListens()
    {
        int port;
        using (var taken = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
        {
            port = ((IPEndPoint)taken.Client.LocalEndPoint!).Port;
        }

        using var session = new SnmpSession(new IPEndPoint(IPAddress.Loopback, port), "public");

        Assert.Null(await session.AskAsync(BerTag.GetRequest, [Mib.SysDescr], TestContext.Current.CancellationToken));
    }

    // Only an answer to the request in flight is taken: datagrams with
    // another request id, or malformed, are dropped and the wait goes on.
    // Risk: a late answer to an earlier request, or a forged or broken
    // datagram, taken for the agent's answer.
    [Fact]
    public async Task Ask_TakesOnlyTheAnswerToItsOwnRequest()
    {
        using var agent = new TestAgent(request => [.. Stray(request), .. Proper(request)]);
        using var session = new SnmpSession(new IPEndPoint(IPAddress.Loopback, agent.Port), "public");

        SnmpResponse? answer = await session.AskAsync(BerTag.GetRequest, [Mib.SysDescr], TestContext.Current.CancellationToken);

        Assert.Equal(agent.Last!.Id, answer?.RequestId);
        Assert.Equal("ok"u8.ToArray(), Assert.Single(answer!.Bindings).Value);
    }

    // A search stopped while a request waits stops at once, as a
    // cancellation. Risk: a stopped search that keeps its sockets and
    // waits open, or reports a stop as nothing found.
    [Fact]
    public async Task Ask_StopsAtOnce_WhenTheSearchIsStopped()
    {
        using var agent = new TestAgent(_ => []);
        using var session = new SnmpSession(new IPEndPoint(IPAddress.Loopback, agent.Port), "public");
        using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        var clock = Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.AskAsync(BerTag.GetRequest, [Mib.SysDescr], stop.Token));
        Assert.True(clock.Elapsed < SnmpSession.AnswerWait, $"Stopped after {clock.Elapsed}.");
    }

    // The test agent sends both datagrams in one go: these two are sent
    // first and must be dropped.
    private static byte[][] Stray(TestRequest request) =>
    [
        TestAgent.Response(request with { Id = request.Id + 1 }, 0, 0, [(Mib.SysDescr, BerTag.OctetString, "late"u8.ToArray())]),
        [0x30, 0x03, 0x02],
    ];

    private static byte[][] Proper(TestRequest request) =>
        [TestAgent.Response(request, 0, 0, [(Mib.SysDescr, BerTag.OctetString, "ok"u8.ToArray())])];
}
