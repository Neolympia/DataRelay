namespace DataRelay.Engine.Pieces;

// One call of a stored procedure: its inputs already the values the
// parameters take, and the outputs whose values come back, in order.
public sealed record ProcedureCall(string Procedure, IReadOnlyList<CallInput> Inputs, IReadOnlyList<CallOutput> Outputs);
