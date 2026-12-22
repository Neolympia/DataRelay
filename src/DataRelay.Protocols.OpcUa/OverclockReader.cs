using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Pieces;
using Microsoft.Extensions.Logging;

namespace DataRelay.Protocols.OpcUa;

// The start conditions of a session's overclocked transactions that share one
// interval, read with one request per tick in place of the subscription's
// notifications: a read is not held to the server's minimum sampling interval.
// Each watched tag hears its first value as a subscription's first notification
// would tell it, then only the values that differ from the last it heard. A
// read that fails starts nothing and is logged once until a read succeeds
// again. The next read waits for the one in flight, so ticks missed meanwhile
// are skipped, never queued.
internal sealed partial class OverclockReader : IAsyncDisposable
{
    private readonly Func<IReadOnlyList<PlcTag>, CancellationToken, Task<IReadOnlyList<OverclockReading>>> _read;
    private readonly ILogger _logger;
    private readonly object _gate = new();
    private readonly CancellationTokenSource _stop = new();
    private PeriodicTimer? _timer;
    private Task _loop = Task.CompletedTask;
    private bool _failing;

    // Replaced, never changed, when a tag comes or goes, so the session sees
    // the same list at every tick and prepares its request once.
    private Watched[] _watched = [];
    private IReadOnlyList<PlcTag> _tags = [];

    internal OverclockReader(
        Func<IReadOnlyList<PlcTag>, CancellationToken, Task<IReadOnlyList<OverclockReading>>> read,
        ILogger logger)
    {
        _read = read;
        _logger = logger;
    }

    internal void Start(TimeSpan interval)
    {
        _timer = new PeriodicTimer(interval);
        _loop = Task.Run(LoopAsync);
    }

    // No tag is watched any more.
    internal bool Idle
    {
        get
        {
            lock (_gate)
            {
                return _watched.Length == 0;
            }
        }
    }

    internal IAsyncDisposable Watch(PlcTag tag, WatchedValueHandler onValue)
    {
        var watched = new Watched(tag, onValue);
        lock (_gate)
        {
            _watched = [.. _watched, watched];
            _tags = [.. _watched.Select(entry => entry.Tag)];
        }

        return new Unwatch(this, watched);
    }

    // One tick: reads every watched tag and tells each one what changed.
    internal async Task ReadOnceAsync(CancellationToken ct)
    {
        Watched[] watched;
        IReadOnlyList<PlcTag> tags;
        lock (_gate)
        {
            watched = _watched;
            tags = _tags;
        }

        if (watched.Length == 0)
        {
            return;
        }

        IReadOnlyList<OverclockReading> readings;
        try
        {
            readings = await _read(tags, ct);
        }
        catch (TransactionException ex)
        {
            if (!_failing)
            {
                _failing = true;
                Log.ReadFailed(_logger, ex.Error.Detail);
            }

            return;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // A read that throws what no read should is a bug, logged with
            // what it threw; the reads go on, since a reader that ended here
            // would start nothing again and tell nobody. A cancellation
            // nobody asked for is one of those.
            if (!_failing)
            {
                _failing = true;
                Log.ReadCrashed(_logger, ex);
            }

            return;
        }

        if (_failing)
        {
            _failing = false;
            Log.ReadAgain(_logger);
        }

        for (int i = 0; i < watched.Length; i++)
        {
            watched[i].Hear(readings[i]);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _timer?.Dispose();
        await _loop;
        _stop.Dispose();
    }

    private void Remove(Watched watched)
    {
        watched.Removed = true;
        lock (_gate)
        {
            _watched = [.. _watched.Where(entry => !ReferenceEquals(entry, watched))];
            _tags = [.. _watched.Select(entry => entry.Tag)];
        }
    }

    private async Task LoopAsync()
    {
        try
        {
            while (await _timer!.WaitForNextTickAsync(_stop.Token))
            {
                await ReadOnceAsync(_stop.Token);
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (_stop.IsCancellationRequested)
        {
        }
    }

    private sealed class Watched(PlcTag tag, WatchedValueHandler onValue)
    {
        private bool _heard;
        private OverclockReading _last;

        public PlcTag Tag { get; } = tag;

        // A read already under way when the tag was let go tells it nothing.
        public volatile bool Removed;

        public void Hear(OverclockReading reading)
        {
            if (Removed || (_heard && Equals(_last.Value, reading.Value) && Equals(_last.Unreadable, reading.Unreadable)))
            {
                return;
            }

            bool initial = !_heard;
            _heard = true;
            _last = reading;
            onValue(reading.Value, reading.Unreadable, initial);
        }
    }

    private sealed class Unwatch(OverclockReader owner, Watched watched) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            owner.Remove(watched);
            return ValueTask.CompletedTask;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(2107, LogLevel.Warning, "OPC UA start conditions read by overclock: the read failed, and nothing starts until one succeeds: {Detail}")]
        public static partial void ReadFailed(ILogger logger, string detail);

        [LoggerMessage(2112, LogLevel.Error, "OPC UA start conditions read by overclock: the read threw instead of reporting a failure, and nothing starts until one succeeds.")]
        public static partial void ReadCrashed(ILogger logger, Exception exception);

        [LoggerMessage(2108, LogLevel.Information, "OPC UA start conditions read by overclock: the reads succeed again.")]
        public static partial void ReadAgain(ILogger logger);
    }
}
