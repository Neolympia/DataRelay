using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace DataRelay.Engine.Search;

// The addresses the stations' PLCs are at. A host written as a name is
// resolved once for each search, since its answer is asked for at every
// reading of it.
internal sealed class StationAddresses(Func<string, CancellationToken, Task<IPAddress[]>> resolve, TimeProvider clock)
{
    // A name no server knows must not hold up the list of devices.
    internal static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);

    private readonly ConcurrentDictionary<string, Lazy<Task<IPAddress[]>>> _resolved = new(StringComparer.OrdinalIgnoreCase);

    // The station whose PLC is at each address, the first listed when two
    // name one.
    public async Task<IReadOnlyDictionary<IPAddress, string>> OfAsync(IReadOnlyList<StationHost> stations)
    {
        IPAddress[][] addresses = await Task.WhenAll(stations.Select(station => AddressesAsync(station.Host)));
        Dictionary<IPAddress, string> byAddress = [];
        for (int at = 0; at < stations.Count; at++)
        {
            foreach (IPAddress address in addresses[at])
            {
                byAddress.TryAdd(address, stations[at].Station);
            }
        }

        return byAddress;
    }

    private Task<IPAddress[]> AddressesAsync(string host) =>
        IPAddress.TryParse(host, out IPAddress? address)
            ? Task.FromResult<IPAddress[]>([address])
            : _resolved.GetOrAdd(host, name => new Lazy<Task<IPAddress[]>>(() => ResolveAsync(name))).Value;

    private async Task<IPAddress[]> ResolveAsync(string name)
    {
        using var time = new CancellationTokenSource(Wait, clock);
        try
        {
            // Off the caller's thread and no longer than that: a system's
            // resolver may block, or not heed the token.
            return await Task.Run(() => resolve(name, time.Token), time.Token).WaitAsync(time.Token);
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException or ArgumentException)
        {
            return [];
        }
    }
}
