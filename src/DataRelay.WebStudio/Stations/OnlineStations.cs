using DataRelay.Engine.Configuration;

namespace DataRelay.WebStudio.Stations;

// The online side: for every station the engine is running, the file it came
// from and the exact text it was started with. The engine only keeps the
// validated model; comparing with an edited file needs what was written.
public sealed class OnlineStations
{
    private readonly object _gate = new();
    private readonly Dictionary<string, OnlineStation> _byName = new(StringComparer.OrdinalIgnoreCase);

    // Seeded with the stations the process started with.
    public OnlineStations(IReadOnlyDictionary<string, StationSource> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);

        foreach ((string name, StationSource source) in sources)
        {
            _byName[name] = new OnlineStation(name, StationId.Of(source.File), source.Json);
        }
    }

    public IReadOnlyList<OnlineStation> All
    {
        get
        {
            lock (_gate)
            {
                return [.. _byName.Values.OrderBy(station => station.Name, StringComparer.OrdinalIgnoreCase)];
            }
        }
    }

    public OnlineStation? ByName(string name)
    {
        lock (_gate)
        {
            return _byName.GetValueOrDefault(name);
        }
    }

    public OnlineStation? ById(string id)
    {
        lock (_gate)
        {
            return _byName.Values.FirstOrDefault(station => station.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        }
    }

    public void Set(OnlineStation station)
    {
        lock (_gate)
        {
            _byName[station.Name] = station;
        }
    }

    public void Remove(string name)
    {
        lock (_gate)
        {
            _byName.Remove(name);
        }
    }
}

public sealed record OnlineStation(string Name, string Id, string Json);
