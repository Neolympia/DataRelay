using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.AspNetCore.SignalR;

namespace DataRelay.WebStudio.Live;

// The dashboards connected right now. Who may watch is checked when a channel
// opens, but a channel then stays open for as long as the page does, which
// on a panel can be days; so every open one is held here and closed the
// moment the access it was opened with no longer allows watching.
public sealed class LiveConnections(Func<ClaimsPrincipal, bool> mayWatch)
{
    private readonly ConcurrentDictionary<string, HubCallerContext> _open = new(StringComparer.Ordinal);

    public IReadOnlyCollection<string> Ids => [.. _open.Keys];

    public void Opened(HubCallerContext connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        _open[connection.ConnectionId] = connection;
    }

    public void Closed(HubCallerContext connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        _open.TryRemove(connection.ConnectionId, out _);
    }

    public void CloseThoseNoLongerAllowed()
    {
        foreach (HubCallerContext connection in _open.Values)
        {
            if (connection.User is not { } principal || !mayWatch(principal))
            {
                connection.Abort();
                _open.TryRemove(connection.ConnectionId, out _);
            }
        }
    }
}
