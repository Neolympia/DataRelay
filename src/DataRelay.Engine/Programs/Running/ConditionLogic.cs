using DataRelay.Contracts;
using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Programs.Running;

// Whether a start condition holds on the values and events it is given.
internal static class ConditionLogic
{
    // Null when it cannot be known: a comparison on a tag with no value is
    // neither true nor false, and neither is its negation.
    public static bool? Holds(Condition condition, Func<PlcTag, object?> valueOf, Func<Edge, bool> happened)
    {
        return condition switch
        {
            AllOf all => Combined(all.Parts, valueOf, happened, decisive: false),
            AnyOf any => Combined(any.Parts, valueOf, happened, decisive: true),
            NotOf not => !Holds(not.Inner, valueOf, happened),
            Compare compare => valueOf(compare.Tag) is { } current ? Compares(compare, current) : null,
            Edge edge => happened(edge),
            _ => false
        };
    }

    // One part that is decisive settles the whole, whatever the others are:
    // a false one an AND, a true one an OR. Without it, one unknown part
    // leaves the whole unknown.
    private static bool? Combined(IReadOnlyList<Condition> parts, Func<PlcTag, object?> valueOf, Func<Edge, bool> happened, bool decisive)
    {
        bool? combined = !decisive;
        foreach (Condition part in parts)
        {
            bool? held = Holds(part, valueOf, happened);
            if (held == decisive)
            {
                return decisive;
            }

            combined = held is null ? null : combined;
        }

        return combined;
    }

    private static bool Compares(Compare compare, object current)
    {
        return compare.Operator switch
        {
            ComparisonOperator.Equal => Equals(current, compare.Value),
            ComparisonOperator.NotEqual => !Equals(current, compare.Value),
            ComparisonOperator.Greater => PlcComparison.Compare(current, compare.Value) > 0,
            ComparisonOperator.Less => PlcComparison.Compare(current, compare.Value) < 0,
            ComparisonOperator.GreaterOrEqual => PlcComparison.Compare(current, compare.Value) >= 0,
            ComparisonOperator.LessOrEqual => PlcComparison.Compare(current, compare.Value) <= 0,
            _ => false
        };
    }
}
