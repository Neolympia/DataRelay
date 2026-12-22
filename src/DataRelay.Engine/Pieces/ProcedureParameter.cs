namespace DataRelay.Engine.Pieces;

// A parameter as the database declares it. TypeName is spelled the way the
// station file writes a type, or is the type's own name when the provider
// cannot pass it; Type is null exactly then.
public sealed record ProcedureParameter(string Name, string TypeName, ParameterType? Type, bool IsOutput);
