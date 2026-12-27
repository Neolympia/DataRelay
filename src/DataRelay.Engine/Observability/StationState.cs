using DataRelay.Engine.Configuration;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Observability;

// One station's live state. Every update takes the station's own lock, so
// stations never contend with each other and the worst case is the 256
// transactions of a single PLC brushing past one another for a few
// nanoseconds each.
internal sealed class StationState : IStationObserver
{
    private readonly Action _changed;
    private readonly object _gate = new();

    private Station _station;
    private Dictionary<string, TransactionState> _transactions;

    private StationStatus _status = StationStatus.Waiting;
    private DateTimeOffset _since = DateTimeOffset.UtcNow;
    private string? _lastConnectionError;
    private readonly Dictionary<string, PlcWarning> _warnings = new(StringComparer.Ordinal);

    public StationState(Station station, Action changed)
    {
        _station = station;
        _changed = changed;
        _transactions = station.Transactions.ToDictionary(
            transaction => transaction.Name,
            transaction => new TransactionState(transaction),
            StringComparer.Ordinal);
    }

    // The station now runs a revised configuration. Transactions that were
    // left alone keep their counters; the ones restarted or added start from
    // nothing, and the ones removed are dropped.
    public void Revised(Station station, IReadOnlyCollection<string> restarted)
    {
        ArgumentNullException.ThrowIfNull(station);
        ArgumentNullException.ThrowIfNull(restarted);

        Change(() =>
        {
            _transactions = station.Transactions.ToDictionary(
                transaction => transaction.Name,
                transaction => !restarted.Contains(transaction.Name) && _transactions.TryGetValue(transaction.Name, out TransactionState? kept)
                    ? kept
                    : new TransactionState(transaction),
                StringComparer.Ordinal);
            _station = station;
        });
    }

    // What the last session warned of says nothing about the next one.
    public void Connecting()
    {
        Change(() =>
        {
            _warnings.Clear();
            MoveTo(StationStatus.Connecting);
        });
    }

    // The session raises its warnings in order, so the later one of a code
    // is the newer.
    public void Warned(PlcWarning warning)
    {
        ArgumentNullException.ThrowIfNull(warning);
        Change(() => _warnings[warning.Code] = warning);
    }

    // An old error says nothing about a station that has connected since: kept, it
    // would be shown as the cause of a later clean stop.
    public void Connected()
    {
        Change(() =>
        {
            _lastConnectionError = null;
            MoveTo(StationStatus.Connected);
        });
    }

    private const int LongestReason = 500;

    // A disconnection that gives no reason keeps the last one given: it is
    // still why the station is not connected. Whatever answers at the PLC's
    // address writes part of the reason, which goes to every open page at
    // each change: it is cut to what anybody reads.
    public void Disconnected(string? reason)
    {
        Change(() =>
        {
            _lastConnectionError = reason is null ? _lastConnectionError : ForeignText.Abridged(reason, LongestReason);
            MoveTo(StationStatus.Waiting);
        });
    }

    // The reason stays as the connection's error, the one place the page
    // and the terminal look for why a station is not connected.
    public void CredentialUnusable(string reason)
    {
        Change(() =>
        {
            _lastConnectionError = reason;
            MoveTo(StationStatus.CredentialUnusable);
        });
    }

    public void RunStarted(string transaction)
    {
        Update(transaction, state =>
        {
            state.Runs++;
            state.LastOutcome = RunOutcome.Running;
            state.LastRunAt = DateTimeOffset.UtcNow;
        });
    }

    public void RunSucceeded(string transaction, TimeSpan duration)
    {
        Update(transaction, state =>
        {
            state.LastOutcome = RunOutcome.Succeeded;
            state.LastDurationMs = duration.TotalMilliseconds;
            state.LastErrorMessage = null;
        });
    }

    public void RunFailed(string transaction, TimeSpan duration, string message)
    {
        Update(transaction, state =>
        {
            state.Failures++;
            state.LastOutcome = RunOutcome.Failed;
            state.LastDurationMs = duration.TotalMilliseconds;
            state.LastErrorMessage = message;
        });
    }

    // A superseded run leaves the counters where they are: it never reached
    // the PLC, so counting it as either a success or a failure would lie.
    public void RunSuperseded(string transaction)
    {
        Update(transaction, state => state.LastOutcome = RunOutcome.Superseded);
    }

    public StationSnapshot ToSnapshot()
    {
        lock (_gate)
        {
            return new StationSnapshot(
                _station.Name,
                _station.PlcConnection.Address,
                _status,
                _since,
                _lastConnectionError,
                [.. _warnings.Values],
                [.. _station.Transactions.Select(transaction => _transactions[transaction.Name].ToSnapshot())]);
        }
    }

    // One change under the lock, so a snapshot never shows half of it, then
    // the version moved.
    private void Change(Action change)
    {
        lock (_gate)
        {
            change();
        }

        _changed();
    }

    // Called under the lock.
    private void MoveTo(StationStatus status)
    {
        if (_status != status)
        {
            _status = status;
            _since = DateTimeOffset.UtcNow;
        }
    }

    private void Update(string transaction, Action<TransactionState> update)
    {
        Change(() =>
        {
            if (_transactions.TryGetValue(transaction, out TransactionState? state))
            {
                update(state);
            }
        });
    }
}
