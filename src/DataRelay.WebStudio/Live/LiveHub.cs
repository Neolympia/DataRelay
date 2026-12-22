using DataRelay.Engine.Observability;
using Microsoft.AspNetCore.SignalR;

namespace DataRelay.WebStudio.Live;

// The live channel to the dashboard. A browser that has just connected gets
// the current picture straight away instead of waiting for the next change,
// which for a quiet plant could be a long time.
public sealed class LiveHub(EngineState state, LiveConnections connections) : Hub
{
    public const string StateMessage = "state";

    public override Task OnConnectedAsync()
    {
        connections.Opened(Context);
        return Clients.Caller.SendAsync(StateMessage, state.Snapshot());
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        connections.Closed(Context);
        return base.OnDisconnectedAsync(exception);
    }
}
