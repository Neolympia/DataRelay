using System.Diagnostics;
using DataRelay.Engine.Pieces;

namespace DataRelay.WebStudio.Tests.Stations;

// Stands in for the PLCs behind the editor's panel: an endpoint is reachable
// as the given function says, or never answers when it says null; every node
// is answered with the browse given, and every string's length with the
// length given, after saying the probes it sent, or never when it is null.
// It asks for the wait given, two seconds to reach and ten for the rest by
// default. The real browser and probe are tried against the bench's
// S7-1500 in the engine's smoke tests.
internal sealed class StandInBrowser(
    Func<PlcLink, bool?> reachable, PlcBrowse? browse = null, PlcBrowse? length = null, int probes = 0, TimeSpan? wait = null, Action? probed = null) : IPlcBrowser, IPlcLengthProbe
{
    private readonly Lock _gate = new();
    private int _waiting;

    public List<(PlcLink Plc, string? Address)> Browsed { get; } = [];

    // The most children each browse asked for.
    public List<int> Limits { get; } = [];

    public List<(PlcLink Plc, string Address)> Measured { get; } = [];

    public TimeSpan ReachWait { get; } = wait ?? TimeSpan.FromSeconds(2);

    public TimeSpan BrowseWait { get; } = wait ?? TimeSpan.FromSeconds(10);

    public TimeSpan Wait => BrowseWait;

    public int ReachChecks { get; private set; }

    // The most reachability checks that were waiting at the same time.
    public int MostAtOnce { get; private set; }

    public async Task<bool> IsReachableAsync(PlcLink plc, CancellationToken ct)
    {
        lock (_gate)
        {
            ReachChecks++;
            MostAtOnce = Math.Max(MostAtOnce, ++_waiting);
        }

        try
        {
            if (reachable(plc) is { } answer)
            {
                return answer;
            }

            await Task.Delay(Timeout.Infinite, ct);
            throw new UnreachableException();
        }
        finally
        {
            lock (_gate)
            {
                _waiting--;
            }
        }
    }

    public async Task<PlcBrowse> ChildrenAsync(PlcLink plc, string? address, int limit, CancellationToken ct)
    {
        lock (_gate)
        {
            Browsed.Add((plc, address));
            Limits.Add(limit);
        }

        if (browse is not null)
        {
            return browse;
        }

        await Task.Delay(Timeout.Infinite, ct);
        throw new UnreachableException();
    }

    public async Task<PlcBrowse> StringLengthAsync(PlcLink plc, string address, Action probing, CancellationToken ct)
    {
        lock (_gate)
        {
            Measured.Add((plc, address));
        }

        for (int sent = 0; sent < probes; sent++)
        {
            probing();
        }

        probed?.Invoke();
        if (length is not null)
        {
            return length;
        }

        await Task.Delay(Timeout.Infinite, ct);
        throw new UnreachableException();
    }
}
