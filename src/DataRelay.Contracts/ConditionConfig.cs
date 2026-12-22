namespace DataRelay.Contracts;

// The start condition of a transaction, composed of small blocks. Exactly one
// member is set in each node: a combination of other conditions, or a leaf
// that watches a tag. The file allows any of them to be missing, as a draft
// may; the parser says which one is.
public sealed record ConditionConfig(
    IReadOnlyList<ConditionConfig>? All = null,
    IReadOnlyList<ConditionConfig>? Any = null,
    ConditionConfig? Not = null,
    CompareConfig? Compare = null,
    EventConfig? Event = null);

// A tag held against a value; the value is text, converted to the tag's type by
// the parser. Is, when left out, stays missing rather than taking the enum's
// first member: a comparison whose operator was forgotten must be refused, not
// read as Equal, nor an event as a rising edge.
public sealed record CompareConfig(TagConfig? Tag, ComparisonOperator? Is, string? Value);

public sealed record EventConfig(TagConfig? Tag, EventKind? Is);

// Equal rather than Equals, which every C# type already has as a method.
public enum ComparisonOperator
{
    Equal,
    NotEqual,
    Greater,
    Less,
    GreaterOrEqual,
    LessOrEqual
}

// Something that happens in an instant rather than a state that holds.
public enum EventKind
{
    RisingEdge,
    FallingEdge,
    Changed
}
