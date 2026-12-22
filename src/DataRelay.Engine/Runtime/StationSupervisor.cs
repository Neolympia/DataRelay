using DataRelay.Engine.Configuration;
using DataRelay.Engine.Dispatch;
using DataRelay.Engine.Observability;
using DataRelay.Engine.Pieces;
using Microsoft.Extensions.Logging;

namespace DataRelay.Engine.Runtime;

// The set of stations the engine is running, changeable while it runs. Each
// station has a stop signal of its own, so replacing or removing one never
// disturbs the others, and none of them is tied to whoever asked for the
// change: a station applied from a web request must outlive the request.
public sealed partial class StationSupervisor : IAsyncDisposable
{
    private const int ConcurrentConnects = 16;

    private readonly IPlcSessionFactory _plcFactory;
    private readonly IStationExecutors _executors;
    private readonly EngineState _state;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<StationSupervisor> _logger;
    private readonly TimeSpan? _initialBackoff;

    // Shared by every station, whenever it was started: the point is to
    // stagger connections across the whole process.
    private readonly SemaphoreSlim _connectGate = new(ConcurrentConnects);

    // Changes go through one at a time. Two of them racing on the same
    // station could otherwise leave two runners driving the same PLC tags.
    private readonly SemaphoreSlim _changes = new(1, 1);

    private readonly Dictionary<string, Running> _running = new(StringComparer.OrdinalIgnoreCase);

    private bool _disposed;

    // Begun once, by whichever of StopAllAsync and DisposeAsync comes first.
    private readonly Lazy<Task> _stopAll;

    public StationSupervisor(
        IPlcSessionFactory plcFactory,
        IStationExecutors executors,
        EngineState state,
        ILoggerFactory loggerFactory,
        TimeSpan? initialBackoff = null)
    {
        ArgumentNullException.ThrowIfNull(plcFactory);
        ArgumentNullException.ThrowIfNull(executors);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(loggerFactory);

        _plcFactory = plcFactory;
        _executors = executors;
        _state = state;
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<StationSupervisor>();
        _initialBackoff = initialBackoff;
        _stopAll = new Lazy<Task>(StopForGoodAsync);
    }

    // The configuration each running station was started with: what the
    // engine is actually running, whatever a file says now.
    public IReadOnlyList<Station> Stations
    {
        get
        {
            lock (_running)
            {
                return [.. _running.Values.Select(running => running.Runner.Station).OrderBy(station => station.Name, StringComparer.OrdinalIgnoreCase)];
            }
        }
    }

    public Station? Find(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        lock (_running)
        {
            return _running.TryGetValue(name, out Running? running) ? running.Runner.Station : null;
        }
    }

    // Makes a running station that is waiting to connect try again now
    // (StationRunner.RetryNow); false when no station of that name runs.
    public bool RetryNow(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        lock (_running)
        {
            if (!_running.TryGetValue(name, out Running? running))
            {
                return false;
            }

            running.Runner.RetryNow();
            return true;
        }
    }

    // Starts the station, or brings the running one of the same name up to
    // date. When the station-wide settings are the same, the change is made
    // transaction by transaction and everything that did not change keeps
    // running untouched. Otherwise the old station is stopped and awaited
    // before the new one starts, so the two never serve the same start or
    // write the same answer. Either way stopping lets runs in flight finish
    // and answer the PLC first; a start that comes in between is not served,
    // and the PLC's timeout and retry take care of it. A credential changed
    // since the station connected counts as a station-wide change: whoever
    // applies has just had the procedures checked against the new value, and
    // runs on the old one would go to a database nobody checked.
    public async Task ApplyAsync(Station station, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(station);

        await _changes.WaitAsync(ct);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            Running? current;
            lock (_running)
            {
                current = _running.GetValueOrDefault(station.Name);
            }

            if (current is not null
                && current.Runner.Station.SharesStationSettingsWith(station)
                && (current.Runner.Executor is not { } executor || _executors.IsCurrent(executor, station.Database)))
            {
                await current.Runner.ReviseAsync(station);
                return;
            }

            Running? previous = Take(station.Name);
            if (previous is not null)
            {
                await previous.StopAsync();
                Log.Replacing(_logger, station.Name);
            }

            _state.Track(station);
            Start(station);
        }
        finally
        {
            _changes.Release();
        }
    }

    public async Task RemoveAsync(string name, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(name);

        await _changes.WaitAsync(ct);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            Running? running = Take(name);
            if (running is null)
            {
                return;
            }

            await running.StopAsync();
            _state.Forget(running.Runner.Name);
            Log.Removed(_logger, running.Runner.Name);
        }
        finally
        {
            _changes.Release();
        }
    }

    // Stops every station for good, together rather than one after the
    // other: with hundreds of them, each waiting on its own PLC, shutdown
    // would otherwise take as long as all of them put together. Whoever
    // calls it gives it the deadline (EngineService).
    public Task StopAllAsync() => _stopAll.Value;

    // Waits for the stations to stop, unless a stop was already begun: then
    // its caller has given it its deadline, and waiting here past it would
    // hold the process beyond the time the service manager allows.
    public async ValueTask DisposeAsync()
    {
        bool begun = _stopAll.IsValueCreated;
        Task stopAll = _stopAll.Value;
        if (!begun)
        {
            await stopAll;
        }

        if (stopAll.IsCompleted)
        {
            _connectGate.Dispose();
        }
    }

    // Marked disposed before the stations stop and under the same turn that
    // changes check it in: a change already waiting for its turn must not
    // start a station after the last one stopped, which nobody would stop.
    // The turn itself is never disposed, so that every change still queued
    // gets it, finds the supervisor closed and hands it on.
    private async Task StopForGoodAsync()
    {
        await _changes.WaitAsync();
        try
        {
            _disposed = true;
            await StopEveryStationAsync();
        }
        finally
        {
            _changes.Release();
        }
    }

    private async Task StopEveryStationAsync()
    {
        Running[] all;
        lock (_running)
        {
            all = [.. _running.Values];
            _running.Clear();
        }

        await Task.WhenAll(all.Select(running => running.StopAsync()));
    }

    private Running? Take(string name)
    {
        lock (_running)
        {
            return _running.Remove(name, out Running? running) ? running : null;
        }
    }

    private void Start(Station station)
    {
#pragma warning disable CA2000 // Owned by _running from here on; Running.StopAsync disposes both
        var runner = new StationRunner(station, _plcFactory, _executors, _state, _connectGate, _loggerFactory, _initialBackoff);
        var stop = new CancellationTokenSource();
#pragma warning restore CA2000
        var running = new Running(runner, stop, runner.RunAsync(stop.Token));

        lock (_running)
        {
            _running[station.Name] = running;
        }
    }

    private sealed record Running(StationRunner Runner, CancellationTokenSource Stop, Task Run)
    {
        // StationRunner turns cancellation into a normal end, so awaiting it
        // is only waiting, never an exception to handle.
        public async Task StopAsync()
        {
            try
            {
                await Stop.CancelAsync();
                await Run;
            }
            finally
            {
                Stop.Dispose();
                Runner.Dispose();
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(5100, LogLevel.Information, "Station {Station}: replaced with a new configuration.")]
        public static partial void Replacing(ILogger logger, string station);

        [LoggerMessage(5101, LogLevel.Information, "Station {Station}: removed.")]
        public static partial void Removed(ILogger logger, string station);
    }
}
