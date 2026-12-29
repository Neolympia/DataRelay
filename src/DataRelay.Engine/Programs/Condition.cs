using DataRelay.Contracts;
using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Programs;

// A validated start condition. Combinations hold their parts in order, and
// two conditions are equal when they say the same thing: a record compares
// lists by reference, which would make every program read from a file differ
// from the one already running.
public abstract record Condition
{
    // Each tag once, however many times the condition names it: what a watch
    // on it listens to.
    public IReadOnlyList<PlcTag> Tags() =>
        [.. Leaves(this).Select(TagOf).DistinctBy(tag => tag.Address, StringComparer.Ordinal)];

    private static PlcTag TagOf(Condition leaf) => leaf switch
    {
        Compare compare => compare.Tag,
        Edge edge => edge.Tag,
        _ => throw new InvalidOperationException("A condition ends in comparisons and events.")
    };

    // Each tag a comparison names, once.
    public IReadOnlyList<PlcTag> ComparedTags() =>
        [.. Leaves(this).OfType<Compare>().Select(compare => compare.Tag).DistinctBy(tag => tag.Address, StringComparer.Ordinal)];

    public IReadOnlyList<Edge> Edges() => [.. Leaves(this).OfType<Edge>()];

    // The comparisons and events, without what combines them.
    private static IEnumerable<Condition> Leaves(Condition condition)
    {
        return condition switch
        {
            AllOf all => all.Parts.SelectMany(Leaves),
            AnyOf any => any.Parts.SelectMany(Leaves),
            NotOf not => Leaves(not.Inner),
            _ => [condition]
        };
    }
}

public sealed record AllOf(IReadOnlyList<Condition> Parts) : Condition
{
    public bool Equals(AllOf? other) => other is not null && Parts.SequenceEqual(other.Parts);

    public override int GetHashCode() => Parts.Count;
}

public sealed record AnyOf(IReadOnlyList<Condition> Parts) : Condition
{
    public bool Equals(AnyOf? other) => other is not null && Parts.SequenceEqual(other.Parts);

    public override int GetHashCode() => Parts.Count;
}

public sealed record NotOf(Condition Inner) : Condition;

// Value already holds the CLR type the tag's PLC type maps to.
public sealed record Compare(PlcTag Tag, ComparisonOperator Operator, object Value) : Condition;

public sealed record Edge(PlcTag Tag, EventKind Kind) : Condition;
