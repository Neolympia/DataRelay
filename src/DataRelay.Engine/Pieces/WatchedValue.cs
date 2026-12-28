using DataRelay.Engine.Diagnostics;

namespace DataRelay.Engine.Pieces;

// What a watched tag was heard to hold: null when the PLC had no value to
// give. A value the tag's type cannot hold is null with the error that says
// why, since a session cannot throw on the thread that delivers it.
public readonly record struct WatchedValue(string Address, object? Value, TransactionError? Unreadable);
