using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Tests.Runtime;

// An in-memory PLC: a value per tag, watches that hear when a test
// raises a change, and a record of every write batch in the order it arrived.
public sealed class FakePlcSession : IPlcSession
{
    private readonly List<IReadOnlyList<PlcTag>> _readLists = [];
    private readonly object _gate = new();
    private readonly Dictionary<string, object?> _values = [];
    private readonly Dictionary<string, TransactionError> _unreadable = [];
    private readonly List<(IReadOnlyList<PlcTag> Tags, WatchedValuesHandler Handler)> _watches = [];
    private readonly Dictionary<string, int> _watched = [];
    private readonly Dictionary<string, int?> _overclocks = [];
    private readonly Dictionary<string, List<WeakReference>> _listeners = [];
    private readonly List<IReadOnlyList<PlcValueWrite>> _writes = [];
    private readonly TaskCompletionSource<string> _lost = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task<string> SessionLost => _lost.Task;

    public void DropConnection(string reason = "PLC session lost.") => _lost.TrySetResult(reason);

    public event EventHandler<PlcWarning>? Warned;

    // The session warns of something about its PLC.
    public void Warn(PlcWarning warning) => Warned?.Invoke(this, warning);

    public bool IsDisposed { get; private set; }

    // Closing throws something unforeseen, as a stack in a bad state might.
    public bool CrashesOnClose { get; init; }

    public ValueTask DisposeAsync()
    {
        IsDisposed = true;
        return CrashesOnClose
            ? ValueTask.FromException(new InvalidOperationException("The stack fell over while closing."))
            : ValueTask.CompletedTask;
    }

    public TransactionError? WriteFailure { get; set; }

    // Thrown by every write instead of a TransactionException.
    public Exception? WriteCrash { get; set; }

    // Thrown by every watch, as a tag the PLC does not have.
    public TransactionError? WatchFailure { get; init; }

    // Thrown by every watch instead of a TransactionException, as a bug would.
    public Exception? WatchCrash { get; init; }

    // Thrown when a watch is closed, before it lets go, as a bug would.
    public Exception? UnwatchCrash { get; set; }

    // Awaited by every watch before it is made, with the watch's token, as a
    // PLC that keeps its session and takes its time to answer.
    public Func<CancellationToken, Task>? WatchHold { get; set; }

    // Awaited by every read before it answers, with the read's token.
    public Func<CancellationToken, Task>? ReadHold { get; set; }

    public TimeSpan WriteDelay { get; set; }

    // One for each start condition watched, whatever its tags.
    public int WatchCount
    {
        get
        {
            lock (_gate)
            {
                return _watches.Count;
            }
        }
    }

    public IReadOnlyList<IReadOnlyList<PlcValueWrite>> Writes
    {
        get
        {
            lock (_gate)
            {
                return [.. _writes];
            }
        }
    }

    public void Set(string address, object? value)
    {
        lock (_gate)
        {
            _values[address] = value;
            _unreadable.Remove(address);
        }
    }

    // Leaves a tag holding what its type cannot carry, as a date of month 13
    // on a real PLC: a watch begun now first hears the error.
    public void SetUnreadable(string address, TransactionError error)
    {
        lock (_gate)
        {
            _values[address] = null;
            _unreadable[address] = error;
        }
    }

    // Changes a tag and tells whoever watches it, the way a data change
    // notification would arrive from a server.
    public void Raise(string address, object? value) => RaiseTogether((address, value));

    // Changes tags whose new values reach whoever watches them together, as
    // one message of a server carries them.
    public void RaiseTogether(params (string Address, object? Value)[] values) =>
        Raise([.. values.Select(value => new WatchedValue(value.Address, value.Value, null))]);

    // Changes a tag to what its type cannot carry and notifies its
    // watchers with the error, as the real session does.
    public void RaiseUnreadable(string address, TransactionError error) => Raise([new WatchedValue(address, null, error)]);

    private void Raise(WatchedValue[] values)
    {
        List<(IReadOnlyList<PlcTag> Tags, WatchedValuesHandler Handler)> watches;
        lock (_gate)
        {
            foreach (WatchedValue value in values)
            {
                _values[value.Address] = value.Value;
                if (value.Unreadable is { } error)
                {
                    _unreadable[value.Address] = error;
                }
                else
                {
                    _unreadable.Remove(value.Address);
                }
            }

            watches = [.. _watches];
        }

        foreach ((IReadOnlyList<PlcTag> tags, WatchedValuesHandler handler) in watches)
        {
            WatchedValue[] heard = [.. values.Where(value => tags.Any(tag => tag.Address == value.Address))];
            if (heard.Length > 0)
            {
                handler(heard, isFirst: false);
            }
        }
    }

    public object? LastWritten(string address)
    {
        lock (_gate)
        {
            for (int i = _writes.Count - 1; i >= 0; i--)
            {
                PlcValueWrite? match = _writes[i].FirstOrDefault(w => w.Tag.Address == address);
                if (match is not null)
                {
                    return match.Value;
                }
            }
        }

        throw new InvalidOperationException($"Nothing was ever written to {address}.");
    }

    // The overclock the last watch of a tag asked for, null for the
    // protocol's own way of hearing changes.
    public int? OverclockOf(string address)
    {
        lock (_gate)
        {
            return _overclocks.TryGetValue(address, out int? overclock)
                ? overclock
                : throw new InvalidOperationException($"Nothing ever watched {address}.");
        }
    }

    public async Task<IAsyncDisposable> WatchAsync(
        IReadOnlyList<PlcTag> tags,
        int? readEveryMs,
        WatchedValuesHandler onValues,
        CancellationToken ct)
    {
        if (WatchHold is { } hold)
        {
            await hold(ct);
        }

        if (WatchFailure is not null)
        {
            throw new TransactionException(WatchFailure);
        }

        if (WatchCrash is not null)
        {
            throw WatchCrash;
        }

        (IReadOnlyList<PlcTag> Tags, WatchedValuesHandler Handler) entry = (tags, onValues);
        WatchedValue[] current;
        lock (_gate)
        {
            _watches.Add(entry);
            foreach (PlcTag tag in tags)
            {
                _overclocks[tag.Address] = readEveryMs;
                _watched[tag.Address] = _watched.GetValueOrDefault(tag.Address) + 1;
                if (!_listeners.TryGetValue(tag.Address, out List<WeakReference>? listeners))
                {
                    _listeners[tag.Address] = listeners = [];
                }

                listeners.Add(new WeakReference(onValues.Target));
            }

            current =
            [
                .. tags.Select(tag => new WatchedValue(
                    tag.Address,
                    _values.TryGetValue(tag.Address, out object? held) ? held : Zero(tag.Type),
                    _unreadable.GetValueOrDefault(tag.Address)))
            ];
        }

        onValues(current, isFirst: true);
        return new Watch(() =>
        {
            if (UnwatchCrash is not null)
            {
                throw UnwatchCrash;
            }

            lock (_gate)
            {
                _watches.Remove(entry);
            }
        });
    }

    // A tag nobody has written yet holds its type's zero, as on a real PLC,
    // so a watch first hears a value rather than nothing.
    private static object? Zero(PlcType type) =>
        type == TestTypes.Small ? (short)0 : type == TestTypes.Flag ? false : null;

    // Every list a read was asked for, as passed: the real session prepares
    // a request once per list, so the same block must pass the same one.
    public IReadOnlyList<IReadOnlyList<PlcTag>> ReadLists
    {
        get
        {
            lock (_gate)
            {
                return [.. _readLists];
            }
        }
    }

    public async Task<IReadOnlyList<object?>> ReadAsync(IReadOnlyList<PlcTag> tags, CancellationToken ct)
    {
        lock (_gate)
        {
            _readLists.Add(tags);
        }

        if (ReadHold is { } hold)
        {
            await hold(ct);
        }

        lock (_gate)
        {
            return tags
                .Select(tag => _values.TryGetValue(tag.Address, out object? value) ? value : null)
                .ToList();
        }
    }

    public async Task WriteAsync(IReadOnlyList<PlcValueWrite> writes, CancellationToken ct)
    {
        if (WriteDelay > TimeSpan.Zero)
        {
            await Task.Delay(WriteDelay, ct);
        }

        if (WriteCrash is not null)
        {
            throw WriteCrash;
        }

        if (WriteFailure is not null)
        {
            throw new TransactionException(WriteFailure);
        }

        lock (_gate)
        {
            _writes.Add([.. writes]);
            foreach (PlcValueWrite write in writes)
            {
                _values[write.Tag.Address] = write.Value;
            }
        }
    }

    // How many times the tag was ever watched, closed watches
    // included: a transaction left alone by a change is watched once.
    public int WatchesMadeTo(string address)
    {
        lock (_gate)
        {
            return _watched.GetValueOrDefault(address);
        }
    }

    // Whoever watched the tag, held weakly: a test can tell whether a
    // transaction that was taken away has really been let go of.
    public IReadOnlyList<WeakReference> ListenersOf(string address)
    {
        lock (_gate)
        {
            return [.. _listeners.GetValueOrDefault(address) ?? []];
        }
    }

    // Closing a watch stops its calls, as on a real session.
    private sealed class Watch(Action close) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            close();
            return ValueTask.CompletedTask;
        }
    }
}
