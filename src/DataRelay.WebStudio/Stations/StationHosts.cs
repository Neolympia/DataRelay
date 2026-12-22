using DataRelay.Contracts;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Search;

namespace DataRelay.WebStudio.Stations;

// The machines the stations' PLCs are at, for a search of devices to tell
// those already in use. A running station counts where it runs, and a saved
// one where its file says, drafts included: either is a PLC somebody has
// made a station for.
public sealed class StationHosts(StationFolder folder, OnlineStations online, PieceCatalog catalog)
{
    public async Task<IReadOnlyList<StationHost>> ListAsync(CancellationToken ct)
    {
        List<StationHost> hosts = [];
        foreach (OnlineStation running in online.All)
        {
            Add(running.Id, running.Json);
        }

        foreach (string id in folder.Ids())
        {
            Add(id, await folder.ReadAsync(id, ct));
        }

        return hosts;

        void Add(string id, string? text)
        {
            StationConfig? config = StationReader.Read(text);
            if (PlcLinkParser.HostWritten(config?.Plc, catalog) is { Length: > 0 } host)
            {
                hosts.Add(new StationHost(string.IsNullOrWhiteSpace(config?.Name) ? id : config.Name, host));
            }
        }
    }
}
