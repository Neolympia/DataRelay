using DataRelay.Engine.Diagnostics;

namespace DataRelay.Engine.Pieces;

// What a watched tag is heard to hold. The first call carries the value the
// tag already held when the watch began, never a change: isFirst lets the
// runner take it as the baseline for edge detection without treating it as
// a start. Each later call carries a value the tag took since, at least one
// that differs from the call before. A value the tag's type cannot hold
// arrives as null with the error that says why, since the session cannot
// throw on the thread that delivers it.
public delegate void WatchedValueHandler(object? value, TransactionError? unreadable, bool isFirst);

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

    // Tells onValue the tag's value and then its changes. With readEveryMs,
    // one of the protocol's IPlcProtocol.OverclockIntervals, the tag is read
    // at that interval; without, the protocol hears its changes as it best
    // can. Disposing the result stops the calls.
    Task<IAsyncDisposable> WatchAsync(
        PlcTag tag,
        int? readEveryMs,
        WatchedValueHandler onValue,
        CancellationToken ct);

    Task<IReadOnlyList<object?>> ReadAsync(IReadOnlyList<PlcTag> tags, CancellationToken ct);

    Task WriteAsync(IReadOnlyList<PlcValueWrite> writes, CancellationToken ct);
}
