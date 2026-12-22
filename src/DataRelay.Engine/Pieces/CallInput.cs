namespace DataRelay.Engine.Pieces;

// A parameter given to a procedure, null for the database's null.
public sealed record CallInput(string Parameter, ParameterType Type, object? Value);
