using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Pieces;
using Microsoft.Extensions.Logging;
using Opc.Ua;
using Opc.Ua.Client;

namespace DataRelay.Protocols.OpcUa;

// IPlcSession on top of one OPC UA session with one subscription that carries
// every start condition's tag of the station, but those of overclocked
// transactions, read by an OverclockReader per interval. Node addresses are
// resolved against the server's namespace table once and cached; the read
// request for a tag list is built once per list and reused, since the lists
// never change after validation. Reads and writes address a node by the id the
// server registered for it at its first use in the session, which spares the
// server the lookup of its name at every request; errors still name the tag as
// the station writes it. A list whose values are too large for one message is
// split by size first, by the controller's dialect, and an array larger than
// one request in slices joined again here; each part may still name thousands
// of tags, more than a PLC accepts in one request, and the SDK's session
// splits it by the limits the server declares when the session opens, so
// nothing here counts nodes.
internal sealed partial class OpcUaPlcSession : IPlcSession, IWithdrawable
{
    private readonly ISession _session;
    private readonly Subscription _subscription;
    private readonly ITelemetryContext _telemetry;
    private readonly ILogger _logger;
    // Why the session ended, as the station's status shows it: an operator
    // who took the trust away must not read it as a broken link.
    private const string Lost = "PLC session lost.";
    private const string Distrusted = "The PLC's certificate is no longer trusted.";
    private const string Unheard = "The PLC stopped reporting the start conditions.";

    // Zero asks an OPC UA server for the fastest publishing and sampling it
    // grants. How soon a start is seen is decided where the PLC is
    // configured, by the server's minimums, and never slowed down from here.
    private const int Fastest = 0;

    // A close the server does not answer, its link gone, is waited for no
    // longer than this: the library would wait minutes, all of them before
    // the station could connect again, and the server ends the session on
    // its own once its timeout runs out.
    internal static readonly TimeSpan CloseWait = TimeSpan.FromSeconds(5);

    private readonly TaskCompletionSource<string> _lost = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ConcurrentDictionary<string, NodeId> _resolved = new(StringComparer.Ordinal);
    private readonly ConditionalWeakTable<IReadOnlyList<PlcTag>, ReadPlan> _readRequests = new();
    private readonly RegisteredNodes _registered;
    private readonly int _mostBytes;
    private readonly IOpcUaDialect _dialect;

    // When the subscription was first found silent; zero while it is heard.
    private long _silentSince;

    // Two registrations may finish in either order: the total is read and
    // raised under this lock, so the warning raised last is the largest.
    private readonly object _warningGate = new();

    // One reader per overclock interval, made when a start condition first
    // asks for it, so the session sends one request per interval whatever
    // the number of transactions that share it. Guarded by _readersGate,
    // since two transactions may arm at once.
    private readonly Dictionary<int, OverclockReader> _readers = [];
    private readonly object _readersGate = new();
    private bool _closed;

    private OpcUaPlcSession(ISession session, IOpcUaDialect dialect, Subscription subscription, ITelemetryContext telemetry, ILogger logger, int mostBytes)
    {
        _session = session;
        _mostBytes = mostBytes;
        _dialect = dialect;
        _subscription = subscription;
        _telemetry = telemetry;
        _logger = logger;
        _registered = new RegisteredNodes(
            Resolve,
            async (names, ct) => (await session.RegisterNodesAsync(null, names, ct)).RegisteredNodeIds,
            logger);

        _session.KeepAlive += OnKeepAlive;
        _session.SessionClosing += OnSessionClosing;
        _subscription.PublishStatusChanged += OnPublishStatusChanged;
    }

    public Task<string> SessionLost => _lost.Task;

    public event EventHandler<PlcWarning>? Warned;

    Task IWithdrawable.SessionLost => _lost.Task;

    // The link is healthy but must end: the station lets its runs in flight
    // answer, closes the session and connects again, as after a lost link.
    public void Withdraw() => _lost.TrySetResult(Distrusted);

    internal static Task<OpcUaPlcSession> CreateAsync(
        ISession session,
        IOpcUaDialect dialect,
        ITelemetryContext telemetry,
        ILogger logger,
        CancellationToken ct) => CreateAsync(session, dialect, telemetry, logger, dialect.MostBytes, ct);

    // A smaller mostBytes lets a test split small arrays in slices on a
    // real server, which no data block of the bench is large enough to need.
    internal static async Task<OpcUaPlcSession> CreateAsync(
        ISession session,
        IOpcUaDialect dialect,
        ITelemetryContext telemetry,
        ILogger logger,
        int mostBytes,
        CancellationToken ct)
    {
        // The counts need the interval, which only the server's answer
        // names: these are for 100 ms, a common minimum of an S7-1500, which
        // saves the second request there; a server that granted another
        // interval gets its counts below.
        SubscriptionCounts counts = SubscriptionCounts.For(100);
        var subscription = new Subscription(telemetry, new SubscriptionOptions
        {
            DisplayName = "DataRelay start conditions",
            PublishingInterval = Fastest,
            PublishingEnabled = true,
            KeepAliveCount = counts.KeepAlive,
            LifetimeCount = counts.Lifetime,
            MaxNotificationsPerPublish = 1000
        });

        session.AddSubscription(subscription);
        await subscription.CreateAsync(ct);

        SubscriptionCounts granted = SubscriptionCounts.For(subscription.CurrentPublishingInterval);
        if (granted != counts)
        {
            subscription.KeepAliveCount = granted.KeepAlive;
            subscription.LifetimeCount = granted.Lifetime;
            await subscription.ModifyAsync(ct);
        }

        // What the server granted, and the limits the SDK splits reads and
        // writes by, are where a run's timing starts from.
        OperationLimits limits = session.OperationLimits;
        Log.Granted(logger, subscription.CurrentPublishingInterval, subscription.CurrentKeepAliveCount, subscription.CurrentLifetimeCount, limits.MaxNodesPerRead, limits.MaxNodesPerWrite);

        return new OpcUaPlcSession(session, dialect, subscription, telemetry, logger, mostBytes);
    }

    // Without an interval, a monitored item of the session's subscription,
    // sampled as fast as the server grants; its first notification carries
    // the value the node held.
    public async Task<IAsyncDisposable> WatchAsync(PlcTag tag, int? readEveryMs, WatchedValueHandler onValue, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(onValue);

        string address = tag.Address;

        if (readEveryMs is int interval)
        {
            // Asked for now, so that a tag the server does not have fails the
            // arming, as it does for a subscription: read at every tick it
            // would only be a tag without a value, and nobody would know why
            // the transaction never starts.
            await ReadEachAsync([tag], (_, result) =>
            {
                if (BrowseCalls.IsUnknownNode(result.StatusCode))
                {
                    throw new TransactionException(new TransactionError(ErrorCode.PlcWatchFailed, $"{address}: {result.StatusCode}"));
                }
            }, ct);
            return OverclockWatch(interval, tag, onValue);
        }

        var item = new MonitoredItem(_telemetry, new MonitoredItemOptions
        {
            DisplayName = address,
            StartNodeId = Resolve(address),
            AttributeId = Attributes.Value,
            SamplingInterval = Fastest,
            QueueSize = 10,
            DiscardOldest = true
        });

        // Notifications for one item arrive in order on the publish thread, so
        // a plain flag is enough to tell the first one apart.
        bool initialDelivered = false;
        item.Notification += (_, e) =>
        {
            if (e.NotificationValue is not MonitoredItemNotification notification)
            {
                return;
            }

            bool initial = !initialDelivered;
            initialDelivered = true;

            // Converted as a read converts, so a condition compares the same
            // value a read block would hand on: a DATE_AND_TIME's bytes are
            // a new array at every notification and never equal by reference.
            // A notification with a bad status carries no value, whatever the
            // type, and stays null as it does for every other type.
            object? value;
            try
            {
                Variant held = notification.Value.WrappedValue;
                value = held.IsNull ? null : _dialect.FromServer(held, tag, address, 0);
            }
            catch (TransactionException ex)
            {
                onValue(null, ex.Error, initial);
                return;
            }

            onValue(value, null, initial);
        };

        // An item that is not watched in the end, whatever the reason, leaves
        // the subscription.
        bool watched = false;
        _subscription.AddItem(item);
        try
        {
            try
            {
                await _subscription.ApplyChangesAsync(ct);
            }
            catch (ServiceResultException ex) when (ct.IsCancellationRequested)
            {
                throw Interruption.Cancellation(ex, ct);
            }
            catch (ServiceResultException ex)
            {
                throw new TransactionException(new TransactionError(ErrorCode.PlcWatchFailed, $"{address}: {ex.Message}"), ex);
            }

            if (!item.Created)
            {
                throw new TransactionException(new TransactionError(
                    ErrorCode.PlcWatchFailed,
                    $"{address}: {item.Status.Error?.ToString() ?? "the server did not create the monitored item"}"));
            }

            watched = true;
        }
        finally
        {
            if (!watched)
            {
                _subscription.RemoveItem(item);
            }
        }

        Log.SamplingGranted(_logger, address, item.Status.SamplingInterval);
        return new ItemSubscription(this, item);
    }

    public async Task<IReadOnlyList<object?>> ReadAsync(IReadOnlyList<PlcTag> tags, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tags);

        var values = new object?[tags.Count];
        await ReadEachAsync(tags, (piece, result) =>
        {
            PlcTag tag = tags[piece.Index];
            if (result.IsBad)
            {
                throw new TransactionException(new TransactionError(
                    ErrorCode.PlcReadFailed,
                    $"{Place(tag.Address, piece)}: {result.StatusCode}"));
            }

            object? value = _dialect.FromServer(result.WrappedValue, piece.Tag, tag.Address, piece.Offset);
            values[piece.Index] = piece.Slice
                ? _dialect.Join(values[piece.Index] as Array, (Array)value!, tag.Elements!.Value, piece.Offset)
                : value;
        }, ct);

        return values;
    }

    // Reads start conditions for an overclock, each tag on its own: a tag
    // the server has no value for comes as null and one its type cannot
    // hold with its error, as a subscription's notification tells them, so
    // one bad tag does not blind the others. Start conditions are single
    // tags, never arrays, so no tag is read in slices.
    private async Task<IReadOnlyList<OverclockReading>> ReadOverclockedAsync(IReadOnlyList<PlcTag> tags, CancellationToken ct)
    {
        var readings = new OverclockReading[tags.Count];
        await ReadEachAsync(tags, (piece, result) =>
        {
            PlcTag tag = tags[piece.Index];
            if (result.IsBad || result.WrappedValue.IsNull)
            {
                return;
            }

            try
            {
                readings[piece.Index] = new OverclockReading(_dialect.FromServer(result.WrappedValue, tag, tag.Address, 0), null);
            }
            catch (TransactionException ex)
            {
                readings[piece.Index] = new OverclockReading(null, ex.Error);
            }
        }, ct);

        return readings;
    }

    public async Task WriteAsync(IReadOnlyList<PlcValueWrite> writes, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(writes);

        // The values are converted before anything is asked of the PLC, so
        // one that cannot be sent costs no request. A write split in parts is
        // not atomic, as one the SDK splits by nodes is not: a part that fails
        // leaves the parts before it written.
        List<TagPiece[]> parts = _dialect.Split([.. writes.Select(write => write.Tag)], _mostBytes);
        var requests = new WriteValue[parts.Count][];
        bool unregistered = false;
        for (int r = 0; r < parts.Count; r++)
        {
            requests[r] = new WriteValue[parts[r].Length];
            for (int i = 0; i < parts[r].Length; i++)
            {
                TagPiece piece = parts[r][i];
                PlcValueWrite write = writes[piece.Index];
                string what = write.Tag.Address;
                Variant value = write.Value switch
                {
                    null => Variant.Null,
                    _ when piece.Slice => _dialect.ToServer(_dialect.Slice(write.Value, write.Tag, piece.Offset, piece.Tag.Elements!.Value, what), piece.Tag, what, piece.Offset),
                    _ => _dialect.ToServer(write.Value, write.Tag, what, 0)
                };
                unregistered |= !_registered.TryGet(write.Tag.Address, out NodeId id);
                requests[r][i] = new WriteValue
                {
                    NodeId = id,
                    AttributeId = Attributes.Value,
                    IndexRange = _dialect.Range(piece.Tag),
                    Value = new DataValue(value)
                };
            }
        }

        if (unregistered)
        {
            await RegisterAsync(writes.Select(write => write.Tag.Address), ct);
            for (int r = 0; r < parts.Count; r++)
            {
                for (int i = 0; i < parts[r].Length; i++)
                {
                    requests[r][i].NodeId = Registered(writes[parts[r][i].Index].Tag.Address);
                }
            }
        }

        for (int r = 0; r < parts.Count; r++)
        {
            WriteResponse response;
            try
            {
                response = await _session.WriteAsync(null, requests[r], ct);
            }
            catch (ServiceResultException ex) when (ct.IsCancellationRequested)
            {
                throw Interruption.Cancellation(ex, ct);
            }
            catch (ServiceResultException ex)
            {
                throw new TransactionException(new TransactionError(ErrorCode.PlcWriteFailed, ex.Message), ex);
            }

            for (int i = 0; i < parts[r].Length; i++)
            {
                TagPiece piece = parts[r][i];
                if (StatusCode.IsBad(response.Results[i]))
                {
                    throw new TransactionException(new TransactionError(
                        ErrorCode.PlcWriteFailed,
                        $"{Place(writes[piece.Index].Tag.Address, piece)}: {response.Results[i]}"));
                }
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _session.KeepAlive -= OnKeepAlive;
        _session.SessionClosing -= OnSessionClosing;
        _subscription.PublishStatusChanged -= OnPublishStatusChanged;
        _lost.TrySetResult(Lost);

        // The readers stop before the session closes, so no read of theirs
        // meets a closed session; the session closes whatever stopping them
        // throws, which still reaches the station.
        OverclockReader[] readers;
        lock (_readersGate)
        {
            _closed = true;
            readers = [.. _readers.Values];
            _readers.Clear();
        }

        try
        {
            foreach (OverclockReader reader in readers)
            {
                await reader.DisposeAsync();
            }
        }
        finally
        {
            await CloseSessionAsync();
        }
    }

    // Disposed whatever closing throws, so a failure the layer below did not
    // foresee leaves nothing of the session open.
    private async Task CloseSessionAsync()
    {
        try
        {
            using var bounded = new CancellationTokenSource(CloseWait);
            await _session.CloseAsync((int)CloseWait.TotalMilliseconds, closeChannel: true, bounded.Token);
        }
        catch (OperationCanceledException)
        {
            Log.CloseFailed(_logger, "the server did not answer in time");
        }
        catch (ServiceResultException ex)
        {
            // Closing a session whose link is already gone fails by definition
            // and there is nothing left to do about it.
            Log.CloseFailed(_logger, ex.Message);
        }
        finally
        {
            _session.Dispose();
        }
    }

    // Where in a tag a failure is: the tag, or the elements of the piece a
    // request carried.
    private static string Place(string address, TagPiece piece) =>
        piece.Slice ? $"{address}, elements {piece.Offset} to {piece.Offset + piece.Tag.Elements - 1}" : address;

    // An address becomes a node here, once per session.
    private NodeId Resolve(string address)
    {
        return _resolved.GetOrAdd(address, static (address, state) =>
        {
            ExpandedNodeId node = state.Dialect.NodeOf(address);
            NodeId resolved = ExpandedNodeId.ToNodeId(node, state.Session.NamespaceUris);
            return resolved.IsNull
                ? throw new TransactionException(new TransactionError(
                    ErrorCode.PlcTagNotFound,
                    $"{address}: the server does not know namespace '{node.NamespaceUri}'."))
                : resolved;
        }, (Session: _session, Dialect: _dialect));
    }

    private async ValueTask RegisterAsync(IEnumerable<string> addresses, CancellationToken ct)
    {
        if (await _registered.RegisterAsync(addresses, ct))
        {
            lock (_warningGate)
            {
                Warned?.Invoke(this, new PlcWarning(_dialect.NodesByNameWarning, new Dictionary<string, object> { ["count"] = _registered.ByName }));
            }
        }
    }

    // Sends the requests a list of tags is read with, built at its first
    // read, and hands each node's result to take with the tag or slice it
    // stands for.
    private async Task ReadEachAsync(IReadOnlyList<PlcTag> tags, Action<TagPiece, DataValue> take, CancellationToken ct)
    {
        if (!_readRequests.TryGetValue(tags, out ReadPlan? plan))
        {
            await RegisterAsync(tags.Select(tag => tag.Address), ct);
            plan = _readRequests.GetValue(tags, BuildReadPlan);
        }

        for (int r = 0; r < plan.Requests.Length; r++)
        {
            ReadResponse response;
            try
            {
                response = await _session.ReadAsync(null, 0, TimestampsToReturn.Neither, plan.Requests[r], ct);
            }
            catch (ServiceResultException ex) when (ct.IsCancellationRequested)
            {
                throw Interruption.Cancellation(ex, ct);
            }
            catch (ServiceResultException ex)
            {
                throw new TransactionException(new TransactionError(ErrorCode.PlcReadFailed, ex.Message), ex);
            }

            TagPiece[] pieces = plan.Pieces[r];
            for (int i = 0; i < pieces.Length; i++)
            {
                take(pieces[i], response.Results[i]);
            }
        }
    }

    // The tag joins the reader of its interval, made if there is none, under
    // the same lock that drops an idle reader, so a tag never joins one that
    // is being stopped.
    private ReaderWatch OverclockWatch(int intervalMs, PlcTag tag, WatchedValueHandler onValue)
    {
        lock (_readersGate)
        {
            ObjectDisposedException.ThrowIf(_closed, this);
            if (!_readers.TryGetValue(intervalMs, out OverclockReader? reader))
            {
                reader = new OverclockReader(ReadOverclockedAsync, _logger);
                reader.Start(TimeSpan.FromMilliseconds(intervalMs));
                _readers[intervalMs] = reader;
                Log.Overclocked(_logger, intervalMs);
            }

            return new ReaderWatch(this, intervalMs, reader, tag, onValue);
        }
    }

    // A reader no transaction uses any more stops: left running, it would
    // send an empty tick at its interval until the session closes.
    private async ValueTask DropIfIdleAsync(int intervalMs, OverclockReader reader)
    {
        lock (_readersGate)
        {
            if (!reader.Idle || !_readers.TryGetValue(intervalMs, out OverclockReader? current) || !ReferenceEquals(current, reader))
            {
                return;
            }

            _readers.Remove(intervalMs);
        }

        await reader.DisposeAsync();
        Log.OverclockEnded(_logger, intervalMs);
    }

    private NodeId Registered(string address)
    {
        return _registered.TryGet(address, out NodeId registered) ? registered : Resolve(address);
    }

    private ReadPlan BuildReadPlan(IReadOnlyList<PlcTag> tags)
    {
        TagPiece[][] pieces = [.. _dialect.Split(tags, _mostBytes)];
        ArrayOf<ReadValueId>[] requests =
        [
            .. pieces.Select(request => request
                .Select(piece => new ReadValueId { NodeId = Registered(piece.Tag.Address), AttributeId = Attributes.Value, IndexRange = _dialect.Range(piece.Tag) })
                .ToArrayOf())
        ];
        return new ReadPlan(requests, pieces);
    }

    // A failed keep-alive counts as a lost session: the station connects
    // again from scratch rather than trusting a link that stopped answering.
    // On one gone silent (a cable pulled, a PLC switched off) the SDK waits
    // two intervals for the answer, so it is given up within three.
    private void OnKeepAlive(ISession session, KeepAliveEventArgs e)
    {
        if (e.Status is not null && ServiceResult.IsBad(e.Status))
        {
            Log.KeepAliveFailed(_logger, e.Status.ToString());
            _lost.TrySetResult(Lost);
        }
    }

    // The server drops a subscription nobody has collected from for its
    // lifetime, and a link silent that long can come back with the session
    // still good: reads and keep-alives succeed, and no start is ever heard
    // again. The server speaks at every keep-alive interval, so nothing heard
    // for a whole lifetime means the subscription is gone or about to be, and
    // the station connects again. The SDK raises this at every interval that
    // passes in silence, and once more when the server is heard again; a
    // shorter silence mends by itself. Measured by a clock that setting the
    // computer's time does not move.
    private void OnPublishStatusChanged(Subscription subscription, PublishStateChangedEventArgs e)
    {
        if (!e.Status.HasFlag(PublishStateChangedMask.Stopped))
        {
            Interlocked.Exchange(ref _silentSince, 0);
            return;
        }

        long now = Stopwatch.GetTimestamp();
        long since = Interlocked.CompareExchange(ref _silentSince, now, 0);
        TimeSpan silent = since == 0 ? TimeSpan.Zero : Stopwatch.GetElapsedTime(since, now);
        if (silent.TotalMilliseconds >= subscription.CurrentPublishingInterval * subscription.CurrentLifetimeCount && _lost.TrySetResult(Unheard))
        {
            Log.SubscriptionSilent(_logger, silent);
        }
    }

    private void OnSessionClosing(object? sender, EventArgs e)
    {
        _lost.TrySetResult(Lost);
    }

    // The requests a list of tags is read with, built once per list, and the
    // tag or slice each of their nodes stands for.
    private sealed record ReadPlan(ArrayOf<ReadValueId>[] Requests, TagPiece[][] Pieces);

    // A tag watched by the reader of its interval, which stops once its
    // last tag is let go.
    private sealed class ReaderWatch(OpcUaPlcSession owner, int intervalMs, OverclockReader reader, PlcTag tag, WatchedValueHandler onValue) : IAsyncDisposable
    {
        private readonly IAsyncDisposable _watch = reader.Watch(tag, onValue);

        public async ValueTask DisposeAsync()
        {
            await _watch.DisposeAsync();
            await owner.DropIfIdleAsync(intervalMs, reader);
        }
    }

    private sealed class ItemSubscription(OpcUaPlcSession owner, MonitoredItem item) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            owner._subscription.RemoveItem(item);

            // A session already lost cannot hear the change: asking would cost
            // the library's timeout for every item of the station before it
            // could connect again, and the server drops the items with the
            // session anyway.
            if (owner._lost.Task.IsCompleted)
            {
                return;
            }

            using var bounded = new CancellationTokenSource(CloseWait);
            try
            {
                await owner._subscription.ApplyChangesAsync(bounded.Token);
            }
            catch (Exception ex) when (bounded.IsCancellationRequested && ex is (OperationCanceledException or ServiceResultException))
            {
                // A server that keeps the session alive and does not answer
                // this would hold every change to the stations: the session
                // is over, and the items end with it.
                owner._lost.TrySetResult(Lost);
            }
            catch (ServiceResultException)
            {
                // The session is going away anyway; the server drops the item
                // with the subscription.
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(2100, LogLevel.Warning, "OPC UA keep-alive failed, treating the session as lost: {Status}")]
        public static partial void KeepAliveFailed(ILogger logger, string status);

        [LoggerMessage(2113, LogLevel.Warning, "OPC UA subscription: nothing heard for {Silent}, longer than the server keeps it, treating the session as lost.")]
        public static partial void SubscriptionSilent(ILogger logger, TimeSpan silent);

        [LoggerMessage(2101, LogLevel.Debug, "OPC UA session close failed: {Detail}")]
        public static partial void CloseFailed(ILogger logger, string detail);

        [LoggerMessage(2102, LogLevel.Information, "OPC UA subscription: publishing every {Granted} ms, the fastest the server grants, with a keep-alive after {KeepAliveCount} silent intervals and a lifetime of {LifetimeCount} intervals; the server reads at most {MaxNodesPerRead} and writes at most {MaxNodesPerWrite} nodes per request (0: no limit).")]
        public static partial void Granted(ILogger logger, double granted, uint keepAliveCount, uint lifetimeCount, uint maxNodesPerRead, uint maxNodesPerWrite);

        [LoggerMessage(2103, LogLevel.Information, "OPC UA start condition {Tag}: sampled every {Granted} ms, the fastest the server grants.")]
        public static partial void SamplingGranted(ILogger logger, string tag, double granted);

        [LoggerMessage(2109, LogLevel.Information, "OPC UA start conditions overclocked: read every {Interval} ms, whatever the server's minimum sampling interval.")]
        public static partial void Overclocked(ILogger logger, int interval);

        [LoggerMessage(2111, LogLevel.Information, "OPC UA start conditions overclocked at {Interval} ms: no transaction reads them any more, and the reads stop.")]
        public static partial void OverclockEnded(ILogger logger, int interval);
    }
}
