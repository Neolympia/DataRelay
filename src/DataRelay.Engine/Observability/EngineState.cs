using DataRelay.Engine.Configuration;

namespace DataRelay.Engine.Observability;

// The engine's live state, one entry per station the engine is running. Readers
// take a state snapshot; writers bump a version number instead of raising
// events, so a dashboard can ask "anything new since 4712?" and a thousand runs
// a second cost one interlocked increment each rather than a thousand
// notifications.
public sealed class EngineState
{
    // Guards the set of stations only. Reports from a running station go
    // straight to its StationState, which has a lock of its own, so traffic
    // never queues behind a station being added or removed.
    private readonly object _gate = new();
    private readonly Dictionary<string, StationState> _stations = new(StringComparer.OrdinalIgnoreCase);

    private long _version;

    // The stations a process starts with are shown straight away, as waiting,
    // rather than appearing one by one as their runners get going.
    public EngineState(IReadOnlyList<Station> stations)
    {
        ArgumentNullException.ThrowIfNull(stations);

        foreach (Station station in stations)
        {
            _stations[station.Name] = new StationState(station, Bump);
        }
    }

    public long Version => Interlocked.Read(ref _version);

    // Only a station the state tracks is reported on; anything else gets an
    // observer that discards what it is told.
    public IStationObserver ForStation(Station station)
    {
        ArgumentNullException.ThrowIfNull(station);

        lock (_gate)
        {
            return _stations.TryGetValue(station.Name, out StationState? state)
                ? state
                : NullStationObserver.Instance;
        }
    }

    // A replaced station starts from nothing: the counters it had describe a
    // configuration that no longer runs.
    public void Track(Station station)
    {
        ArgumentNullException.ThrowIfNull(station);

        lock (_gate)
        {
            _stations[station.Name] = new StationState(station, Bump);
        }

        Bump();
    }

    public void Forget(string stationName)
    {
        ArgumentNullException.ThrowIfNull(stationName);

        bool removed;
        lock (_gate)
        {
            removed = _stations.Remove(stationName);
        }

        if (removed)
        {
            Bump();
        }
    }

    public EngineSnapshot Snapshot()
    {
        // Version is read first: a run that lands while the state snapshot is
        // being built then shows up as newer than it, and the reader comes back
        // for it. The other order would let a change be silently missed.
        long version = Version;

        StationState[] stations;
        lock (_gate)
        {
            stations = [.. _stations.Values];
        }

        // By name, so a station that was just replaced keeps its place on a
        // dashboard instead of jumping to the end.
        return new EngineSnapshot(
            version,
            [.. stations.Select(station => station.ToSnapshot()).OrderBy(station => station.Name, StringComparer.OrdinalIgnoreCase)]);
    }

    private void Bump() => Interlocked.Increment(ref _version);
}
