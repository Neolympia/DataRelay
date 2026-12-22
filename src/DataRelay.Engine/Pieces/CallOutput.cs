namespace DataRelay.Engine.Pieces;

// A parameter whose value a procedure hands back.
public sealed record CallOutput(string Parameter, ParameterType Type);
