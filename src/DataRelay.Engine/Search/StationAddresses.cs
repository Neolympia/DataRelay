using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace DataRelay.Engine.Search;

// The addresses the stations' PLCs are at. A host written as a name is
// resolved once for each search, since its answer is asked for at every
// reading of it.
#pragma warning disable CA1001 // The semaphore holds nothing to let go of unless its wait handle is asked for
internal sealed class StationAddresses(Func<string, CancellationToken, Task<IPAddress[]>> resolve, TimeProvider clock)
#pragma warning restore CA1001
{
    // A name no server knows must not hold up the list of devices.
    internal static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);

    // A resolver that blocks keeps a thread, past the wait too, and the
    // engine's runs need them: a station may name any host, and there are up
    // to 256.
    internal const int MostAtOnce = 16;

    private readonly SemaphoreSlim _room = new(MostAtOnce);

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
            await _room.WaitAsync(time.Token);
        }
        catch (OperationCanceledException)
        {
            // Never asked, so nothing is known of it: kept as a name nobody
            // knows, the PLC of a station would look free for as long as the
            // search's results are kept. The next reading asks again.
            _resolved.TryRemove(name, out _);
            return [];
        }

        try
        {
            // Off the caller's thread and no longer than that: a system's
            // resolver may block, or not heed the token.
            return await Task.Run(() => AskAsync(name, time.Token), CancellationToken.None).WaitAsync(time.Token);
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException or ArgumentException)
        {
            return [];
        }
    }

    // The room is given back when the resolver answers, however late.
    private async Task<IPAddress[]> AskAsync(string name, CancellationToken ct)
    {
        try
        {
            return await resolve(name, ct);
        }
        finally
        {
            _room.Release();
        }
    }
}
