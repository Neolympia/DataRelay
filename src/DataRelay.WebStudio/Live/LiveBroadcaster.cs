using DataRelay.Engine.Observability;
using Microsoft.AspNetCore.SignalR;

namespace DataRelay.WebStudio.Live;

// Pushes the engine's state to every open dashboard, but only when there is
// something new and never more often than the interval below. Each tick
// checks every open dashboard's access; past that, a plant where nothing
// happens costs one integer comparison per tick, and one where everything
// happens still costs one message per tick.
public sealed class LiveBroadcaster(EngineState state, IHubContext<LiveHub> hub, LiveConnections connections, TimeSpan? interval = null)
    : BackgroundService
{
    private static readonly TimeSpan DefaultInterval = TimeSpan.FromMilliseconds(500);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        long sent = -1;
        using var ticker = new PeriodicTimer(interval ?? DefaultInterval);

        try
        {
            while (await ticker.WaitForNextTickAsync(stoppingToken))
            {
                // Before anything is sent, so nobody whose access was taken
                // away receives one more picture of the plant.
                connections.CloseThoseNoLongerAllowed();
                if (state.Version == sent)
                {
                    continue;
                }

                EngineSnapshot snapshot = state.Snapshot();
                sent = snapshot.Version;
                await hub.Clients.All.SendAsync(LiveHub.StateMessage, snapshot, stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
    }
}
