namespace DataRelay.Contracts;

// One block between the start and the end. Exactly one member is set.
public sealed record StepConfig(
    ReadStepConfig? Read = null,
    ExecuteStepConfig? Execute = null,
    SetStepConfig? Set = null,
    WriteStepConfig? Write = null);

// A read of one tag or of many; each gives its value a name the blocks
// below it use. A read with a Name is also a packet by that name: all its
// values together, handed to a procedure as one JSON parameter.
public sealed record ReadStepConfig(string? Name, IReadOnlyList<ReadTagConfig>? Tags, int? TimeoutMs = null);

// Elements makes the tag an array of its Type, that many elements long, and
// Start is where they begin, counted from the array's first element whatever
// its lower bound on the PLC.
public sealed record ReadTagConfig(string? As, string? Address, [property: PlcTypeName] string? Type, int? MaxLength = null, int? Elements = null, int? Start = null);

// A stored procedure with its signature. Type is the parameter's type as the
// database states it, in its provider's own words.
public sealed record ExecuteStepConfig(
    string? ProcedureName,
    IReadOnlyList<ProcedureInputConfig>? Inputs,
    IReadOnlyList<ProcedureOutputConfig>? Outputs,
    int? TimeoutMs = null);

// An input takes one of: a datum by name (From), a fixed value (Value), or a
// whole packet as a JSON object (FromPacket).
public sealed record ProcedureInputConfig(string? Parameter, string? Type, string? From = null, string? Value = null, string? FromPacket = null);

// An output's value goes to the datum To names, or - holding a JSON object -
// becomes the packet ToPacket names; with neither it is dropped.
public sealed record ProcedureOutputConfig(string? Parameter, string? Type, string? To = null, string? ToPacket = null);

public sealed record SetStepConfig(string? Variable, string? From = null, string? Value = null);

// With FromPacket, each tag's From names the key it takes from that packet
// rather than a datum.
public sealed record WriteStepConfig(string? Name, IReadOnlyList<WriteTagConfig>? Tags, int? TimeoutMs = null, string? FromPacket = null);

public sealed record WriteTagConfig(string? Address, [property: PlcTypeName] string? Type, int? MaxLength = null, string? From = null, string? Value = null, int? Elements = null, int? Start = null);
