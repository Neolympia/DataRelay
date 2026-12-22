using System.Net;
using DataRelay.Engine.Dispatch;
using DataRelay.Engine.Pieces;
using Microsoft.Extensions.Logging;

namespace DataRelay.Engine.Search;

// The search of devices: one at a time whoever asks for it, since two would
// double what a plant's network is asked. Everybody sees the same one, and
// its results for some minutes after.
public sealed class DeviceSearch : IAsyncDisposable
{
    private readonly SearchParts _parts;
    private readonly Lock _gate = new();

    // One start at a time, since each waits for what goes before it.
    private readonly SemaphoreSlim _starting = new(1, 1);
    private SearchRun? _run;
    private Task _running = Task.CompletedTask;
    private bool _disposed;

    internal DeviceSearch(SearchParts parts) => _parts = parts;

    // On this computer's networks, with the catalog's probes started and the
    // protocols at work.
    public static DeviceSearch OnThisComputer(PieceCatalog catalog, PlcProtocols protocols, ILoggerFactory logging)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(protocols);
        ArgumentNullException.ThrowIfNull(logging);

        return new DeviceSearch(
            new SearchParts(
                catalog,
                [.. catalog.Probes.Select(probe => probe.Start(new ProbeStart(catalog.BridgesOf(probe), logging)))],
                protocols,
                new ComputerNetworks(),
                new SystemMacTable(),
                SearchPace.Usual,
                TimeProvider.System,
                Dns.GetHostAddressesAsync,
                logging.CreateLogger<DeviceSearch>()));
    }

    // Done when the last search begun has ended.
    internal Task Running
    {
        get
        {
            lock (_gate)
            {
                return _running;
            }
        }
    }

    // Whether this began a search: not while one is running, which is then
    // everybody's. First is done before anything is sent, with the very
    // places the search goes to; when it fails, none is begun.
    public async Task<bool> StartAsync(SearchRequest request, Func<IReadOnlyList<SearchPlace>, Task> first)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(first);
        if (request.Ranges.Count > SearchRequest.MostRanges)
        {
            throw new ArgumentException($"A search takes at most {SearchRequest.MostRanges} ranges.", nameof(request));
        }

        await _starting.WaitAsync();
        try
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (_run is { Ended: null })
                {
                    return false;
                }
            }

            SearchRun run = new(_parts, request);
            try
            {
                await first(run.Places);
                Begin(run);
            }
            catch
            {
                run.Dispose();
                throw;
            }

            return true;
        }
        finally
        {
            _starting.Release();
        }
    }

    // Stops the search that is running, if any, for everybody; done once it
    // has ended.
    public Task StopAsync()
    {
        lock (_gate)
        {
            if (_run is { Ended: null } run)
            {
                run.Stop();
            }

            return _running;
        }
    }

    // The search running or the one whose results are kept, with the devices
    // a station already reaches told by the stations as they are now; null
    // when there is none.
    public async Task<SearchStatus?> ReadAsync(IReadOnlyList<StationHost> stations)
    {
        ArgumentNullException.ThrowIfNull(stations);
        SearchRun? run;
        lock (_gate)
        {
            run = Current();
        }

        if (run is null)
        {
            return null;
        }

        IReadOnlyDictionary<IPAddress, string> used = await run.Stations.OfAsync(stations);
        return run.Read(address => used.GetValueOrDefault(address));
    }

    // Done once the search under way has ended: its probes may still be
    // sending when the process lets go of them.
    public async ValueTask DisposeAsync()
    {
        SearchRun? run;
        Task running;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            run = _run;
            running = _running;
            run?.Stop();
        }

        await running;
        run?.Dispose();
    }

    private void Begin(SearchRun run)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _run?.Dispose();
            _run = run;
            _running = Task.Run(run.RunAsync);
        }
    }

    private SearchRun? Current() =>
        _run is { Ended: { } ended } && _parts.Clock.GetUtcNow() - ended >= _parts.Pace.Kept ? null : _run;
}
