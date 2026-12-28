using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using Microsoft.Extensions.Logging.Abstractions;
using Opc.Ua;
using Xunit;

namespace DataRelay.Protocols.OpcUa.Tests;

public sealed class BrowseCallsTests
{
    // A server that has no node at the address asked for says so with one of
    // two statuses, BadNodeIdUnknown or BadNodeIdInvalid, and only those two:
    // any other fault is the PLC being out of reach, not an address that is
    // gone. Risk: a PLC that did not answer reported as a tag that does not
    // exist, or a tag that is gone reported as a PLC down.
    [Theory]
    [InlineData(nameof(StatusCodes.BadNodeIdUnknown), true)]
    [InlineData(nameof(StatusCodes.BadNodeIdInvalid), true)]
    [InlineData(nameof(StatusCodes.Good), false)]
    [InlineData(nameof(StatusCodes.BadTimeout), false)]
    [InlineData(nameof(StatusCodes.BadNodeIdExists), false)]
    [InlineData(nameof(StatusCodes.BadNodeClassInvalid), false)]
    [InlineData(nameof(StatusCodes.BadAttributeIdInvalid), false)]
    public void ANodeIsUnknown_OnlyForTheTwoStatusesThatSayNoSuchNode(string status, bool unknown)
    {
        var code = (StatusCode)typeof(StatusCodes).GetField(status)!.GetValue(null)!;

        Assert.Equal(unknown, BrowseCalls.IsUnknownNode(code));
    }

    // Two looks at most are open on one PLC at once, however many are asked
    // for, from two stations of the same PLC too; the others wait their turn
    // within the time of their own, and a look that ends, also by running out
    // of time, leaves its turn to the next. Tried on a port that takes
    // connections and says nothing. Risk: one account or key opening every
    // session a controller has, with its HMI and SCADA left outside.
    [Fact]
    public async Task LooksAtOnePlc_TakeTwoSessionsAtMost_AndGiveThemBack()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string root = Path.Combine(Path.GetTempPath(), "DataRelayBrowse", Guid.NewGuid().ToString("N"));
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        var accepted = new ConcurrentBag<TcpClient>();
        Task accepting = Task.Run(async () =>
        {
            while (true)
            {
                accepted.Add(await silent.AcceptTcpClientAsync(ct));
            }
        }, ct);
        try
        {
            using OpcUaClient client = await OpcUaClient.CreateAsync(
                new OpcUaClientOptions(root), new Secret("the engine's key password"), NullLoggerFactory.Instance, ct);
            var calls = new BrowseCalls(client);
            using var first = new CancellationTokenSource();
            using var second = new CancellationTokenSource();
            Task[] looks = [.. Enumerable.Range(0, 6).Select(i => LookAsync(calls, $"Station {i % 2}", ((IPEndPoint)silent.LocalEndpoint).Port, i < 4 ? first.Token : second.Token))];

            await Eventually.TrueAsync(() => accepted.Count == BrowseCalls.MostSessions);
            await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
            Assert.Equal(BrowseCalls.MostSessions, accepted.Count);

            await first.CancelAsync();
            await Eventually.TrueAsync(() => accepted.Count == 2 * BrowseCalls.MostSessions);
            await second.CancelAsync();
            await Task.WhenAll(looks);
        }
        finally
        {
            silent.Stop();
            await Assert.ThrowsAnyAsync<Exception>(() => accepting);
            foreach (TcpClient connection in accepted)
            {
                connection.Dispose();
            }

            Directory.Delete(root, recursive: true);
        }
    }

    // Addresses that differ only in how they are written are one PLC's, and
    // share its turns: with the registered port or without one, with a path,
    // in capitals, with a user's name; another port is another server. Risk:
    // each way of writing one address bringing two sessions more, until the
    // controller has none left for its HMI and SCADA.
    [Theory]
    [InlineData("opc.tcp://plc1:4840", "opc.tcp://plc1", true)]
    [InlineData("opc.tcp://plc1:4840", "opc.tcp://PLC1:4840/line/1", true)]
    [InlineData("opc.tcp://plc1:4840", "opc.tcp://somebody@plc1:4840", true)]
    [InlineData("opc.tcp://[fd00::1]:4840", "opc.tcp://[FD00:0::1]", true)]
    [InlineData("opc.tcp://plc1:4840", "opc.tcp://plc1:4841", false)]
    [InlineData("opc.tcp://plc1:4840", "opc.tcp://plc2:4840", false)]
    public void OneAddressWrittenInTwoWays_IsOnePlc(string one, string other, bool same) =>
        Assert.Equal(same, string.Equals(BrowseCalls.PlcOf(new Uri(one)), BrowseCalls.PlcOf(new Uri(other)), StringComparison.OrdinalIgnoreCase));

    // A look that ends when its time does, whichever way it says so.
    private static async Task LookAsync(BrowseCalls calls, string station, int port, CancellationToken time)
    {
        var plc = new PlcLink(station, null!, new OpcUaProtocol(), new OpcUaConnection(new Uri($"opc.tcp://127.0.0.1:{port}"), OpcUaSecurityPolicy.Basic256Sha256));
        try
        {
            PlcBrowse look = await calls.InSessionAsync(plc, null, (_, _, _) => throw new InvalidOperationException("Nothing answered."), time);
            Assert.IsType<PlcUnreachable>(look);
        }
        catch (OperationCanceledException)
        {
            Assert.True(time.IsCancellationRequested);
        }
    }
}
