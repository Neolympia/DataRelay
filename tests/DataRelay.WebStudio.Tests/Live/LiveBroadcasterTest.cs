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

    // Once the engine state changes, the broadcaster sends the dashboard the
    // whole current picture under the state message. Otherwise the page would
    // show a plant that is out of date.
    [Fact]
    public async Task Broadcast_SendsThePictureOnceTheEngineHasDoneSomething()
    {
        var state = new EngineState([_station]);
        using LiveBroadcaster broadcaster = Start(state);

        state.ForStation(_station).RunStarted(TestStation.TransactionName);

        await Eventually.TrueAsync(() => _hub.Sent.Count > 0);
        object?[] message = _hub.Sent[0];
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
        await Eventually.TrueAsync(() => _hub.Sent.Count > 0);

        int afterTheChange = _hub.Sent.Count;
        await Task.Delay(Tick * 10, TestContext.Current.CancellationToken);

        Assert.Equal(afterTheChange, _hub.Sent.Count);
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

        await Eventually.TrueAsync(() => _hub.Sent.Count > 0);
        await Task.Delay(Tick * 5, TestContext.Current.CancellationToken);

        Assert.InRange(_hub.Sent.Count, 1, 3);
        EngineSnapshot last = Assert.IsType<EngineSnapshot>(_hub.Sent[^1][1]);
        Assert.Equal(50, last.Stations[0].Transactions[0].Runs);
    }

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
        var broadcaster = new LiveBroadcaster(state, _hub, new LiveConnections(_ => true), Tick);
        broadcaster.StartAsync(TestContext.Current.CancellationToken).GetAwaiter().GetResult();
        return broadcaster;
    }
}
