using DataRelay.Contracts;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Observability;
using DataRelay.Engine.Pieces;
using Xunit;

namespace DataRelay.Engine.SmokeTests;

// The whole service (EchoBench) reaching a real S7-1500 through a link that
// fails the ways a plant's network fails (FaultyLink): slow, or silent for a
// while as a pulled cable is. The PLC program's own session goes straight to
// the PLC, so only the station's link fails.
[Collection(EchoBlockTurns.Name)]
public sealed class PlcFaultTest(S7PlcFixture plc, SqlServerFixture sql)
    : IClassFixture<S7PlcFixture>, IClassFixture<SqlServerFixture>, IDisposable
{
    private static readonly PhaseTimeoutsConfig Timeouts = new(ReadMs: 1_000, ExecuteMs: 5_000, WriteMs: 5_000);

    private readonly EchoBench _bench = new(plc, sql);

    // A link that goes silent while the station waits for its next run is
    // noticed by the station on its own, which leaves Connected; once the
    // link is back it connects again, on a new connection rather than the
    // one that stopped answering, and serves the next request. Tried with
    // the link silent for twenty seconds. Risk: a station that believes in
    // a dead session and never serves again until DataRelay is restarted.
    [Fact]
    public async Task Service_LinkSilentWhileIdle_ConnectsAgainAndServes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using FaultyLink link = Link();
        await using EchoBench.Running service = await StartAsync(link, SqlServerFixture.EchoProcedureName, ct);
        await WaitForAsync(service, StationStatus.Connected, TimeSpan.FromSeconds(60), ct);
        int opened = link.Opened;

        link.Silence();
        await WaitForAsync(service, status => status != StationStatus.Connected, TimeSpan.FromSeconds(30), ct);
        await Task.Delay(TimeSpan.FromSeconds(20), ct);
        link.Restore();
        await WaitForAsync(service, StationStatus.Connected, TimeSpan.FromSeconds(90), ct);

        Assert.True(link.Opened > opened, "The station resumed the session that had stopped answering.");
        await AssertServedAsync(service, ct);
    }

    // A link that goes silent while a run is in its procedure leaves the
    // PLC without Done: the run cannot write its outputs, and whatever the
    // PLC hears of it once the link is back, it is not success. The station
    // connects again and serves the next request. Tried with the link silent
    // from one second into a three-second procedure until twenty seconds
    // later. Risk: Done raised for outputs never written, or a station that
    // stays down after the link comes back.
    [Fact]
    public async Task Service_LinkSilentMidRun_NeverAnswersDone_AndServesTheNext()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using FaultyLink link = Link();
        await using EchoBench.Running service = await StartAsync(link, SqlServerFixture.EchoSlowlyProcedureName, ct);
        await WaitForAsync(service, StationStatus.Connected, TimeSpan.FromSeconds(60), ct);
        await using IPlcSession probe = await plc.ConnectAsync(service.Station, ct);
        await probe.WriteAsync([new(EchoBench.Doubled, 0)], ct);

        await EchoBench.RequestAsync(probe, 5, "mid", ct);
        await Task.Delay(TimeSpan.FromSeconds(1), ct);
        link.Silence();
        await Task.Delay(TimeSpan.FromSeconds(20), ct);
        link.Restore();
        await WaitForAsync(service, StationStatus.Connected, TimeSpan.FromSeconds(90), ct);

        IReadOnlyList<object?> answer = await probe.ReadAsync([EchoBench.Done], ct);
        Assert.Equal(false, answer[0]);

        await AssertServedAsync(service, ct);
    }

    // A station whose link goes silent lets go of its session without asking
    // the server to drop each start condition first: a session already lost
    // cannot hear it, and every request would cost the library's timeout
    // before the station could try to connect again. Tried with forty
    // transactions: the station attempts a new connection within twenty
    // seconds of leaving Connected. Risk: a station with many transactions
    // kept away from its line for many minutes after a pulled cable.
    [Fact]
    public async Task Service_LinkSilent_LetsGoOfItsSessionWithoutAskingTheServer()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using FaultyLink link = Link();
        await using EchoBench.Running service = await _bench.StartAsync($"opc.tcp://127.0.0.1:{link.Port}", SqlServerFixture.EchoProcedureName, Timeouts, 40, ct);
        await WaitForAsync(service, StationStatus.Connected, TimeSpan.FromSeconds(60), ct);

        link.Silence();
        await WaitForAsync(service, status => status != StationStatus.Connected, TimeSpan.FromSeconds(30), ct);
        var leaving = System.Diagnostics.Stopwatch.StartNew();
        await WaitForAsync(service, StationStatus.Connecting, TimeSpan.FromMinutes(2), ct);
        TimeSpan away = leaving.Elapsed;
        link.Restore();

        Assert.True(away < TimeSpan.FromSeconds(20), $"The station tried again only after {away}.");
    }

    // A PLC slower than usual but within the station's timeouts is served
    // as any other; one slow past the read timeout hears ReadTimeout, as the
    // answer still fits in its own timeout. Tried with every piece of
    // traffic held back 150 ms and 700 ms each way, against a read timeout
    // of one second. Risk: a slow network taken for a failure, or a run that
    // outlasts its timeout without the PLC hearing why.
    [Theory]
    [InlineData(150, 0)]
    [InlineData(700, (int)ErrorCode.ReadTimeout)]
    public async Task Service_SlowPlc_IsServedWithinTheTimeouts_AndToldPastThem(int latencyMs, int code)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using FaultyLink link = Link();
        await using EchoBench.Running service = await StartAsync(link, SqlServerFixture.EchoProcedureName, ct);
        await WaitForAsync(service, StationStatus.Connected, TimeSpan.FromSeconds(60), ct);
        await using IPlcSession probe = await plc.ConnectAsync(service.Station, ct);
        await Task.Delay(1_000, ct);

        link.Latency = TimeSpan.FromMilliseconds(latencyMs);
        await EchoBench.RequestAsync(probe, 21, "slow", ct);
        await EchoBench.WaitForAnswerAsync(probe, TimeSpan.FromSeconds(30), ct);

        IReadOnlyList<object?> values = await probe.ReadAsync([EchoBench.Done, EchoBench.Code, EchoBench.Message], ct);
        Assert.True(code == (int)values[1]!, $"Answered {values[1]}: {values[2]}");
        Assert.Equal(code == 0, values[0]);
    }

    public void Dispose() => _bench.Dispose();

    private FaultyLink Link()
    {
        plc.SkipWhenAbsent();
        sql.SkipWhenAbsent();
        var endpoint = new Uri(plc.EndpointUrl);
        return new FaultyLink(endpoint.Host, endpoint.Port);
    }

    private Task<EchoBench.Running> StartAsync(FaultyLink link, string procedure, CancellationToken ct) =>
        _bench.StartAsync($"opc.tcp://127.0.0.1:{link.Port}", procedure, Timeouts, ct);

    // A request after the fault, with the trigger lowered first: one left
    // raised across the reconnection is taken as already served.
    private async Task AssertServedAsync(EchoBench.Running service, CancellationToken ct)
    {
        await using IPlcSession probe = await plc.ConnectAsync(service.Station, ct);
        await probe.WriteAsync([new(EchoBench.Trigger, (short)0)], ct);
        await Task.Delay(1_000, ct);

        await EchoBench.RequestAsync(probe, 21, "after", ct);
        await EchoBench.WaitForAnswerAsync(probe, TimeSpan.FromSeconds(15), ct);

        IReadOnlyList<object?> values = await probe.ReadAsync([EchoBench.Done, EchoBench.Code, EchoBench.Message, EchoBench.Doubled], ct);
        Assert.True(values[0] is true, $"Run failed with code {values[1]}: {values[2]}");
        Assert.Equal(42, values[3]);
    }

    private static Task WaitForAsync(EchoBench.Running service, StationStatus status, TimeSpan within, CancellationToken ct) =>
        WaitForAsync(service, seen => seen == status, within, ct);

    private static async Task WaitForAsync(EchoBench.Running service, Func<StationStatus, bool> holds, TimeSpan within, CancellationToken ct)
    {
        DateTime deadline = DateTime.UtcNow + within;
        while (!holds(service.Snapshot().Status))
        {
            Assert.True(DateTime.UtcNow < deadline, $"The station stayed {service.Snapshot().Status}.");
            await Task.Delay(100, ct);
        }
    }
}
