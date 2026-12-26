using DataRelay.Engine.Observability;
using Microsoft.AspNetCore.SignalR;

namespace DataRelay.WebStudio.Live;

// Pushes the engine's state to every open dashboard, but only when there is
// something new and never more often than the interval below. Each tick
// checks every open dashboard's access; past that, a plant where nothing
// happens costs one integer comparison per dashboard, and one where
// everything happens still costs one message each. Every dashboard is sent to
// on its own: one that stops reading waits alone, and gets the latest picture
// once it reads again, rather than keeping the plant from the others.
public sealed class LiveBroadcaster(EngineState state, IHubContext<LiveHub> hub, LiveConnections connections, TimeSpan? interval = null)
    : BackgroundService
{
    private static readonly TimeSpan DefaultInterval = TimeSpan.FromMilliseconds(500);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        Dictionary<string, (Task Sending, long Version)> last = new(StringComparer.Ordinal);
        using var ticker = new PeriodicTimer(interval ?? DefaultInterval);

        try
        {
            while (await ticker.WaitForNextTickAsync(stoppingToken))
            {
                // Before anything is sent, so nobody whose access was taken
                // away receives one more picture of the plant.
                connections.CloseThoseNoLongerAllowed();
                IReadOnlyCollection<string> open = connections.Ids;
                foreach (string gone in last.Keys.Except(open).ToList())
                {
                    last.Remove(gone);
                }

                EngineSnapshot? snapshot = null;
                foreach (string dashboard in open)
                {
                    if (last.TryGetValue(dashboard, out (Task Sending, long Version) before)
                        && (before.Version == state.Version || !before.Sending.IsCompleted))
                    {
                        continue;
                    }

                    snapshot ??= state.Snapshot();
                    last[dashboard] = (hub.Clients.Client(dashboard).SendAsync(LiveHub.StateMessage, snapshot, stoppingToken), snapshot.Version);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
    }
}
