using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.NetworkInformation;
using DataRelay.Engine.Pieces;
using Microsoft.Extensions.Logging;

namespace DataRelay.Engine.Search;

// One search, from its start to its end: every address of its scope asked
// through every probe, every cable listened on, and then, only where a probe
// recognised a device, whether a protocol that speaks to its controller
// answers, so the rest of a plant's network is never knocked at.
internal sealed partial class SearchRun : IDisposable
{
    // More than any search finds beyond the addresses it goes through: the
    // rest of a large network is searched by a range.
    internal const int MostExtra = SearchRange.MostAddresses;

    private static readonly Dictionary<string, IReadOnlyDictionary<string, string>> NoFields = [];
    private static readonly Dictionary<string, string> Untyped = [];

    private readonly SearchParts _parts;
    private readonly SearchScope _scope;
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _gate = new();

    private readonly List<Counter> _counters;
    private readonly List<(IRunningProbe Probe, ILinkProbing Links, int Source)> _links = [];
    private readonly SearchFindings _findings;
    private readonly HashSet<(IPAddress Address, string Controller)> _knocking = [];
    private readonly HashSet<string> _failed = [];
    private IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> _fields;
    private SearchAttempt? _trying;
    private SearchState _state = SearchState.Running;
    private DateTimeOffset? _ended;

    public SearchRun(SearchParts parts, SearchRequest request)
    {
        _parts = parts;
        _fields = request.Fields;
        _scope = new SearchScope(parts.Networks.All(), request.Ranges);
        Places = _scope.Places();
        _counters = [.. Places.Select(place => new Counter(place.Kind, place.Name, place.Interface))];
        _findings = new SearchFindings(_scope, _counters.Count);
        _counters.Add(new Counter(SearchSourceKind.Neighbours, "", null));
        foreach (IRunningProbe probe in parts.Probes)
        {
            if (probe.Links is { } links)
            {
                AddLinks(probe, links);
            }
        }

        Stations = new StationAddresses(parts.Resolve, parts.Clock);
        Started = parts.Clock.GetUtcNow();
    }

    // Where it goes by address; the cables of the networks are listened on
    // too.
    public IReadOnlyList<SearchPlace> Places { get; }

    // Where the stations' PLCs are, resolved once for this search.
    public StationAddresses Stations { get; }

    public DateTimeOffset Started { get; }

    // Null while it is running.
    public DateTimeOffset? Ended
    {
        get
        {
            lock (_gate)
            {
                return _ended;
            }
        }
    }

    public void Stop() => _stop.Cancel();

    public void Dispose() => _stop.Dispose();

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "The search ends and says so whatever happened: nobody awaits it to see a fault.")]
    public async Task RunAsync()
    {
        using var time = new CancellationTokenSource(_parts.Pace.Longest, _parts.Clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, time.Token);
        SearchState state;
        try
        {
            await SearchAsync(linked.Token);
            state = SearchState.Finished;
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            state = _stop.IsCancellationRequested ? SearchState.Stopped : SearchState.OutOfTime;
        }
        catch (Exception fault)
        {
            Log.Faulted(_parts.Logger, fault);
            state = SearchState.Failed;
        }

        lock (_gate)
        {
            _state = state;
            _ended = _parts.Clock.GetUtcNow();
            _trying = null;

            // Passwords of reading may be among them, and the results outlive
            // the search.
            _fields = NoFields;
        }
    }

    // The sources, what was asked last and the devices; usedBy gives the
    // station whose PLC is at an address. A link-local network is a source
    // once someone there is asked.
    public SearchStatus Read(Func<IPAddress, string?> usedBy)
    {
        lock (_gate)
        {
            (IReadOnlyList<SearchedDevice> devices, int[] found) = _findings.Read(usedBy, _counters.Count);
            return new SearchStatus(
                _state,
                Started,
                _ended,
                [.. _counters
                    .Select((counter, source) => new SearchSource(
                        counter.Kind, counter.Name, counter.Interface, counter.Done, counter.Total, found[source], counter.Obstacle))
                    .Where((source, at) => source.Total > 0 || at >= _scope.Networks.Count || !_scope.Networks[at].IsLinkLocal)],
                _trying,
                devices,
                _findings.LeftOut);
        }
    }

    private async Task SearchAsync(CancellationToken ct)
    {
        IReadOnlyList<(IPAddress Address, int Source)> addresses = _scope.Addresses();
        HashSet<IPAddress> asked = [.. addresses.Select(entry => entry.Address)];
        Expect(addresses);
        await Task.WhenAll(LinksAsync(ct), AskAllAsync(addresses, ct));

        // Devices seen on a cable or as neighbours at addresses in reach that
        // were not gone through, in a network too large: asked too, and those
        // they name in turn.
        for (int extra = 0; extra < MostExtra;)
        {
            (IPAddress Address, int Source)[] more = [.. Seen()
                .Where(seen => asked.Add(seen.Address))
                .Take(MostExtra - extra)
                .Select(seen => (seen.Address, seen.Source))];
            if (more.Length == 0)
            {
                break;
            }

            extra += more.Length;
            Expect(more);
            await AskAllAsync(more, ct);
        }

        if (Seen().Any(seen => !asked.Contains(seen.Address)))
        {
            LeaveOut();
        }

        await PacedAsync(Seen(), seen => KnockAsync(seen.Address, seen.Controller, ct), ct);
    }

    private Task AskAllAsync(IEnumerable<(IPAddress Address, int Source)> addresses, CancellationToken ct) =>
        PacedAsync(addresses, entry => AskAsync(entry.Address, entry.Source, ct), ct);

    // One begins every so often, with so many in flight at most.
    private async Task PacedAsync<T>(IEnumerable<T> items, Func<T, Task> ask, CancellationToken ct)
    {
        using var slots = new SemaphoreSlim(_parts.Pace.InFlight);
        List<Task> asking = [];
        bool faulted = false;
        try
        {
            foreach (T item in items)
            {
                await slots.WaitAsync(ct);

                // A slot freed by the stop itself, or by a fault that ends
                // the search, begins nothing.
                ct.ThrowIfCancellationRequested();
                if (Volatile.Read(ref faulted))
                {
                    break;
                }

                asking.Add(InSlotAsync(item));
                await Task.Delay(_parts.Pace.Between, _parts.Clock, ct);
            }
        }
        finally
        {
            await Task.WhenAll(asking);
        }

        async Task InSlotAsync(T item)
        {
            try
            {
                await ask(item);
            }
            catch
            {
                Volatile.Write(ref faulted, true);
                throw;
            }
            finally
            {
                slots.Release();
            }
        }
    }

    private async Task AskAsync(IPAddress address, int source, CancellationToken ct)
    {
        FoundDevice[][] found = await Task.WhenAll(_parts.Probes.Select(AskThroughAsync));
        foreach (FoundDevice device in found.SelectMany(devices => devices).Where(device => address.Equals(device.Address) && device.NeighbourOf is null))
        {
            await KnockAsync(address, device.Controller, ct);
        }

        Advance(source);

        async Task<FoundDevice[]> AskThroughAsync(IRunningProbe probe)
        {
            if (probe.Addresses is not { } addresses)
            {
                return [];
            }

            Trying(address, probe.Probe.Name);
            IReadOnlyList<FoundDevice> devices = await GuardedAsync(
                probe.Probe.Name, address, addresses.Wait, token => addresses.AtAsync(address, FieldsOf(probe), token), ct) ?? [];
            return Keep(probe, devices, source, address);
        }
    }

    // A probe that fails to say what keeps it off the cables is one that
    // failed: it listens on none, and the search goes on.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Whatever a piece throws, the search goes on with the rest.")]
    private void AddLinks(IRunningProbe probe, ILinkProbing links)
    {
        ProbeObstacle? obstacle = null;
        try
        {
            obstacle = links.Obstacle();
            if (obstacle is null)
            {
                _links.Add((probe, links, _counters.Count));
            }
        }
        catch (Exception fault)
        {
            Log.ObstacleFailed(_parts.Logger, fault, probe.Probe.Name);
        }

        _counters.Add(new Counter(SearchSourceKind.Link, probe.Probe.Name, null) { Obstacle = obstacle });
    }

    private Task LinksAsync(CancellationToken ct)
    {
        // Two addresses of one interface are on one cable.
        ProbeLink[] cables = [.. _scope.Networks.Select(network => network.Link).DistinctBy(link => link.Interface)];
        return Task.WhenAll(_links.Select(async each =>
        {
            Expect(each.Source, cables.Length);
            foreach (ProbeLink cable in cables)
            {
                HeardDevices heard = await GuardedAsync(
                    each.Probe.Probe.Name, cable.Address, each.Links.Wait, token => each.Links.OnAsync(cable, FieldsOf(each.Probe), token), ct) ?? HeardDevices.None;
                Keep(each.Probe, heard.Devices, each.Source, null);
                if (heard.LeftOut)
                {
                    LeaveOut();
                }

                Advance(each.Source);
            }
        }));
    }

    private async Task KnockAsync(IPAddress address, string controller, CancellationToken ct)
    {
        (IPAddress, string) pair = (address, controller);
        lock (_gate)
        {
            if (_scope.SourceOf(address) is null || !_knocking.Add(pair))
            {
                return;
            }
        }

        await Task.WhenAll(_parts.Protocols.All
            .Where(protocol => _parts.Catalog.Controller(controller) is { } known && _parts.Catalog.Connects(protocol.Protocol, known))
            .Select(KnockThroughAsync));

        lock (_gate)
        {
            _findings.Knocked(address, controller);
        }

        async Task KnockThroughAsync(IRunningProtocol protocol)
        {
            if (protocol.Knock is not { } knock)
            {
                return;
            }

            string name = protocol.Protocol.Name;
            Trying(address, name);
            if (await GuardedAsync(name, address, knock.Wait, token => knock.KnockAsync(address.ToString(), token), ct) is { } answer)
            {
                lock (_gate)
                {
                    _findings.Answered(controller, new PlcAnswer(name, address, answer));
                }
            }
        }
    }

    // What a piece answers within the time it says it takes. Out of time, or
    // failing, it answered nothing: one piece's fault, said once, never ends
    // the search of the others. A stop does not wait for a piece slow to
    // notice it.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Whatever a piece throws, the search goes on with the rest.")]
    private async Task<T?> GuardedAsync<T>(string piece, IPAddress address, TimeSpan wait, Func<CancellationToken, Task<T>> ask, CancellationToken ct)
    {
        using var time = new CancellationTokenSource(wait, _parts.Clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, time.Token);
        try
        {
            return await ask(linked.Token).WaitAsync(linked.Token);
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            throw new OperationCanceledException(ct);
        }
        catch (OperationCanceledException)
        {
            return default;
        }
        catch (Exception fault)
        {
            bool first;
            lock (_gate)
            {
                first = _failed.Add(piece);
            }

            if (first)
            {
                Log.PieceFailed(_parts.Logger, fault, piece, address.ToString());
            }

            return default;
        }
    }

    private FoundDevice[] Keep(IRunningProbe probe, IReadOnlyList<FoundDevice> devices, int source, IPAddress? asked)
    {
        if (devices.Count == 0)
        {
            return [];
        }

        (IPAddress, PhysicalAddress)? reached = asked is not null && Reached(asked) is { } mac ? (asked, mac) : null;
        int rank = _parts.Probes.ToList().IndexOf(probe);
        lock (_gate)
        {
            return _findings.Keep(probe.Probe.Name, rank, devices, source, reached);
        }
    }

    // The MAC the address was reached at, on one of this computer's
    // networks. One the table gives to other addresses too is a router's
    // answering for them, and would make one device of many.
    private PhysicalAddress? Reached(IPAddress address)
    {
        if (!_scope.Networks.Any(network => network.Reaches(address)))
        {
            return null;
        }

        IReadOnlyList<(IPAddress Address, PhysicalAddress Mac)> table = _parts.Macs.Read();
        PhysicalAddress? mac = table.FirstOrDefault(entry => entry.Address.Equals(address)).Mac;
        return mac is not null && table.All(entry => !entry.Mac.Equals(mac) || entry.Address.Equals(address)) ? mac : null;
    }

    private IReadOnlyDictionary<string, string> FieldsOf(IRunningProbe probe) =>
        _fields.GetValueOrDefault(probe.Probe.Name) ?? Untyped;

    private List<(IPAddress Address, string Controller, int Source)> Seen()
    {
        lock (_gate)
        {
            return _findings.Seen();
        }
    }

    private void LeaveOut()
    {
        lock (_gate)
        {
            _findings.LeaveOut();
        }
    }

    private void Trying(IPAddress address, string piece)
    {
        lock (_gate)
        {
            _trying = new SearchAttempt(address, piece);
        }
    }

    private void Expect(IEnumerable<(IPAddress Address, int Source)> addresses)
    {
        foreach (IGrouping<int, (IPAddress, int)> source in addresses.GroupBy(entry => entry.Source))
        {
            Expect(source.Key, source.Count());
        }
    }

    private void Expect(int source, int count)
    {
        lock (_gate)
        {
            _counters[source].Total += count;
        }
    }

    private void Advance(int source)
    {
        lock (_gate)
        {
            _counters[source].Done++;
        }
    }

    private sealed record Counter(SearchSourceKind Kind, string Name, string? Interface)
    {
        public ProbeObstacle? Obstacle { get; init; }

        public int Done { get; set; }

        public int Total { get; set; }
    }

    private static partial class Log
    {
        [LoggerMessage(5200, LogLevel.Warning, "Device search: {Piece} failed at {Address}; later failures of it in this search are not logged.")]
        public static partial void PieceFailed(ILogger logger, Exception exception, string piece, string address);

        [LoggerMessage(5202, LogLevel.Warning, "Device search: {Piece} could not say whether it can listen on the cables, so it does not.")]
        public static partial void ObstacleFailed(ILogger logger, Exception exception, string piece);

        [LoggerMessage(5201, LogLevel.Error, "Device search: ended by a fault.")]
        public static partial void Faulted(ILogger logger, Exception exception);
    }
}
