using DataRelay.Engine.Configuration;
using DataRelay.Engine.Observability;
using DataRelay.WebStudio.Live;
using Xunit;

namespace DataRelay.WebStudio.Tests.Live;

public sealed class LiveHubTest
{
    // A browser that arrives at three in the morning, when nothing has
    // happened for hours, must still be shown the plant rather than an empty
    // page waiting for the next change.
    [Fact]
    public async Task Connecting_IsAnsweredWithTheCurrentPictureImmediately()
    {
        Station station = TestStation.Create();
        var state = new EngineState([station]);
        state.ForStation(station).Connected();

        var caller = new FakeCaller();
        using var hub = new LiveHub(state, new LiveConnections(_ => true))
        {
            Clients = new FakeCallerClients(caller),
            Context = new FakeCallerContext()
        };

        await hub.OnConnectedAsync();

        object?[] greeting = Assert.Single(caller.Sent);
        Assert.Equal(LiveHub.StateMessage, greeting[0]);
        EngineSnapshot snapshot = Assert.IsType<EngineSnapshot>(greeting[1]);
        Assert.Equal(StationStatus.Connected, snapshot.Stations[0].Status);
    }

    // A connection that has closed is no longer held: when access is later
    // withdrawn, closing those no longer allowed leaves it alone, while one
    // still open is aborted. Held for good, every dashboard ever opened would
    // stay in memory for as long as the studio runs, and be aborted again
    // each time access changes.
    [Fact]
    public async Task ADisconnectedConnection_IsForgotten_AnOpenOneIsClosedWhenAccessEnds()
    {
        var state = new EngineState([TestStation.Create()]);
        var connections = new LiveConnections(_ => false);
        var closed = new FakeCallerContext();
        var open = new FakeCallerContext();
        using var closedHub = new LiveHub(state, connections) { Clients = new FakeCallerClients(new FakeCaller()), Context = closed };
        using var openHub = new LiveHub(state, connections) { Clients = new FakeCallerClients(new FakeCaller()), Context = open };
        await closedHub.OnConnectedAsync();
        await openHub.OnConnectedAsync();

        await closedHub.OnDisconnectedAsync(null);
        connections.CloseThoseNoLongerAllowed();

        Assert.False(closed.Aborted);
        Assert.True(open.Aborted);
    }
}
