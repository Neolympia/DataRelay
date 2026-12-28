namespace DataRelay.Engine.Pieces;

// What the tags watched together are heard to hold, each at most once in a
// call. Those that reached the session together arrive in one call, or a
// condition would be judged on some of what is already known. isFirst says
// they are what the tags already held when the watch began, never changes:
// the runner takes them as the baseline for edge detection without treating
// them as a start. Later calls carry values the tags took since, at least one
// that differs from the call before.
public delegate void WatchedValuesHandler(IReadOnlyList<WatchedValue> heard, bool isFirst);

// Everything the engine needs from a PLC, and nothing about how a protocol
// does it. Reads and writes take whole lists on purpose: each is one round
// trip. Failures surface as TransactionException with the code already
// assigned.
public interface IPlcSession : IAsyncDisposable
{
    // Completes when the link is gone for good and the station should
    // reconnect, with the reason the station's status shows, in English;
    // never faults, never completes while the session is healthy.
    Task<string> SessionLost { get; }

    // Raised when the session works, but less well than it could, for a
    // reason the PLC's own settings can mend. A warning replaces the one
    // with the same code raised before it, in the order raised; the next
    // session starts with none.
    event EventHandler<PlcWarning>? Warned;

    // Tells onValues the tags' values and then their changes; it watches all
    // of them or, throwing, none. With readEveryMs, one of the protocol's
    // IPlcProtocol.OverclockIntervals, the tags are read at that interval;
    // without, the protocol hears their changes as it best can. Disposing the
    // result stops the calls.
    Task<IAsyncDisposable> WatchAsync(
        IReadOnlyList<PlcTag> tags,
        int? readEveryMs,
        WatchedValuesHandler onValues,
        CancellationToken ct);

    Task<IReadOnlyList<object?>> ReadAsync(IReadOnlyList<PlcTag> tags, CancellationToken ct);

    Task WriteAsync(IReadOnlyList<PlcValueWrite> writes, CancellationToken ct);
}
