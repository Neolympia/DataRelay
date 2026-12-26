using System.Security.Claims;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Observability;
using DataRelay.WebStudio.Live;
using Xunit;

namespace DataRelay.WebStudio.Tests.Live;

public sealed class LiveBroadcasterTest
{
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(20);

    private readonly Station _station = TestStation.Create();
    private readonly FakeHub<LiveHub> _hub = new();
    private readonly LiveConnections _connections = new(_ => true);
    private readonly FakeCallerContext _open = new(new ClaimsPrincipal());

    private FakeProxy Dashboard => _hub.To(_open.ConnectionId);

    // Once the engine state changes, the broadcaster sends the dashboard the
    // whole current picture under the state message. Otherwise the page would
    // show a plant that is out of date.
    [Fact]
    public async Task Broadcast_SendsThePictureOnceTheEngineHasDoneSomething()
    {
        var state = new EngineState([_station]);
        using LiveBroadcaster broadcaster = Start(state);

        state.ForStation(_station).RunStarted(TestStation.TransactionName);

        await Eventually.TrueAsync(() => Dashboard.Sent.Count > 0);
        object?[] message = Dashboard.Sent[0];
        Assert.Equal(LiveHub.StateMessage, message[0]);
        EngineSnapshot snapshot = Assert.IsType<EngineSnapshot>(message[1]);
        Assert.Equal(1, snapshot.Stations[0].Transactions[0].Runs);
    }

    // A plant where nothing happens must cost nothing: the broadcaster wakes
    // up, sees the same version number and says nothing at all.
    [Fact]
    public async Task Broadcast_NothingChanged_StaysSilent()
    {
        var state = new EngineState([_station]);
        using LiveBroadcaster broadcaster = Start(state);

        state.ForStation(_station).RunStarted(TestStation.TransactionName);
        await Eventually.TrueAsync(() => Dashboard.Sent.Count > 0);

        int afterTheChange = Dashboard.Sent.Count;
        await Task.Delay(Tick * 10, TestContext.Current.CancellationToken);

        Assert.Equal(afterTheChange, Dashboard.Sent.Count);
    }

    // Several runs inside one interval collapse into a single message that
    // carries the latest picture, not one message per run.
    [Fact]
    public async Task Broadcast_ManyChangesInOneInterval_AreCoalesced()
    {
        var state = new EngineState([_station]);
        IStationObserver observer = state.ForStation(_station);
        using LiveBroadcaster broadcaster = Start(state);

        for (int i = 0; i < 50; i++)
        {
            observer.RunStarted(TestStation.TransactionName);
        }

        await Eventually.TrueAsync(() => Dashboard.Sent.Count > 0);
        await Task.Delay(Tick * 5, TestContext.Current.CancellationToken);

        Assert.InRange(Dashboard.Sent.Count, 1, 3);
        EngineSnapshot last = Assert.IsType<EngineSnapshot>(Dashboard.Sent[^1][1]);
        Assert.Equal(50, last.Stations[0].Transactions[0].Runs);
    }

    // A dashboard that stops reading holds back nobody else: the others go on
    // getting every picture, nothing more is queued for it meanwhile, and the
    // first it gets when it reads again is the latest. Risk: one browser left
    // on a dead link, or one that does it on purpose, freezing the plant on
    // every other screen.
    [Fact]
    public async Task Broadcast_ADashboardThatStopsReading_WaitsAlone()
    {
        var reads = new TaskCompletionSource();
        var stuck = new FakeCallerContext(new ClaimsPrincipal());
        FakeProxy silent = _hub.To(stuck.ConnectionId);
        silent.Reads = reads.Task;
        _connections.Opened(stuck);
        var state = new EngineState([_station]);
        IStationObserver observer = state.ForStation(_station);
        using LiveBroadcaster broadcaster = Start(state);

        await Eventually.TrueAsync(() => silent.Sent.Count > 0);
        for (int runs = 1; runs <= 3; runs++)
        {
            observer.RunStarted(TestStation.TransactionName);
            await Eventually.TrueAsync(() => RunsIn(Dashboard) == runs);
        }

        Assert.Single(silent.Sent);
        reads.SetResult();
        await Eventually.TrueAsync(() => RunsIn(silent) == 3);
        Assert.Equal(2, silent.Sent.Count);
    }

    private static long? RunsIn(FakeProxy dashboard) =>
        dashboard.Sent is [.., { } last] ? Assert.IsType<EngineSnapshot>(last[1]).Stations[0].Transactions[0].Runs : null;

    // Stopping the broadcaster finishes its task without waiting for the next
    // interval. A slow stop would hold up the shutdown of the service.
    [Fact]
    public async Task Broadcast_Stopping_EndsPromptly()
    {
        LiveBroadcaster broadcaster = Start(new EngineState([_station]));

        await broadcaster.StopAsync(TestContext.Current.CancellationToken);

        Assert.True(broadcaster.ExecuteTask!.IsCompleted);
        broadcaster.Dispose();
    }

    private LiveBroadcaster Start(EngineState state)
    {
        _connections.Opened(_open);
        var broadcaster = new LiveBroadcaster(state, _hub, _connections, Tick);
        broadcaster.StartAsync(TestContext.Current.CancellationToken).GetAwaiter().GetResult();
        return broadcaster;
    }
}
