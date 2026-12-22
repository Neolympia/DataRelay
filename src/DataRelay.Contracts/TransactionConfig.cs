namespace DataRelay.Contracts;

// A transaction as a stack of blocks (docs/block-transactions.md): a start,
// the steps in the order they run, and an optional end that answers the PLC.
// Overclock, in milliseconds, reads the start condition at that interval
// instead of subscribing to it; absent, the subscription.
public sealed record TransactionConfig(
    string? Name,
    ConditionConfig? Start,
    IReadOnlyList<VariableConfig>? Variables,
    IReadOnlyList<StepConfig>? Steps,
    EndConfig? End = null,
    int? Overclock = null);

// A local variable lasts one run: every run starts it from Initial.
public sealed record VariableConfig(string? Name, [property: PlcTypeName] string? Type, int? MaxLength = null, string? Initial = null);

// The answer to the PLC, every part of it optional, and the tags to put back
// to a value once the run is over - a trigger set back to 0, say.
public sealed record EndConfig(
    TagConfig? Done = null,
    TagConfig? Error = null,
    TagConfig? ErrorCode = null,
    TagConfig? ErrorMessage = null,
    IReadOnlyList<ResetConfig>? Reset = null);

public sealed record ResetConfig(string? Address, [property: PlcTypeName] string? Type, int? MaxLength = null, string? Value = null);
