using DataRelay.Engine.Diagnostics;

namespace DataRelay.Protocols.OpcUa;

// One start condition's tag as a read found it: its value, null when the
// server had none to give, or the error that says why its type cannot hold
// what the PLC holds.
internal readonly record struct OverclockReading(object? Value, TransactionError? Unreadable);
