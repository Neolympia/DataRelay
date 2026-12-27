using DataRelay.Contracts;
using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Programs.Running;

// Watches the tags a start condition names and says when a run starts: the
// instant the whole condition turns from false to true, and not again until
// it has been false in between. An event holds only at the notification that
// carries it. The values a watch hears first - what the tag already held -
// set the baseline and never start anything: after a restart a
// condition already true may be a request already served.
//
// A comparison on a tag that cannot be read is neither true nor false, and
// so is its negation: taken for false, NOT would make it true, and a run
// would start past an interlock nobody can read. While the whole condition
// is unknown nothing starts and what was last known of it stands, so a
// request already served does not start again when the tag comes back, and
// one raised meanwhile starts then.
//
// Not thread-safe; the runner feeds it one notification at a time.
internal sealed class ConditionWatch
{
    private readonly Condition _condition;
    private readonly Dictionary<string, object?> _values = new(StringComparer.Ordinal);
    private readonly Dictionary<string, PlcType> _types;

    // Null until the condition has once been known.
    private bool? _lastKnown;

    public ConditionWatch(Condition condition)
    {
        ArgumentNullException.ThrowIfNull(condition);
        _condition = condition;
        Tags = condition.Tags();
        _types = Tags.ToDictionary(tag => tag.Address, tag => tag.Type, StringComparer.Ordinal);
    }

    // Each tag once, however many times the condition names it.
    public IReadOnlyList<PlcTag> Tags { get; }

    public bool Observe(string address, object? value, bool isFirst)
    {
        ArgumentNullException.ThrowIfNull(address);

        // A value its tag's type does not admit, which the protocol carried
        // since its encoding holds it, is watched as unknown, as an
        // unreadable one is, and stops the run it starts with
        // ValueNotConvertible, as it would on becoming a datum.
        if (value is not null && _types.TryGetValue(address, out PlcType? type) && !type.Admits(value))
        {
            _values[address] = null;
            Remember();
            throw PlcConvert.NotAdmitted(address, value, type);
        }

        bool hadValue = _values.TryGetValue(address, out object? previous);
        _values[address] = value;

        bool? now = Holds(_condition, isFirst ? null : new Change(address, previous, value, hadValue));
        bool starts = !isFirst && now == true && _lastKnown == false;

        // The event is over once its notification is: what holds from here
        // is the condition without it. Holding on to it instead would wait
        // for a notification that makes it false, which a server sending
        // only changes never delivers between two changes of one tag.
        Remember();
        return starts;
    }

    private void Remember() => _lastKnown = Holds(_condition, null) ?? _lastKnown;

    // Null when it cannot be known.
    private bool? Holds(Condition condition, Change? change)
    {
        return condition switch
        {
            AllOf all => Combined(all.Parts, change, decisive: false),
            AnyOf any => Combined(any.Parts, change, decisive: true),
            NotOf not => !Holds(not.Inner, change),
            Compare compare => _values.GetValueOrDefault(compare.Tag.Address) is { } current ? Compares(compare, current) : null,
            Edge edge => change is { } happened && string.Equals(happened.Address, edge.Tag.Address, StringComparison.Ordinal) && Happens(edge.Kind, happened),
            _ => false
        };
    }

    // One part that is decisive settles the whole, whatever the others are:
    // a false one an AND, a true one an OR. Without it, one unknown part
    // leaves the whole unknown.
    private bool? Combined(IReadOnlyList<Condition> parts, Change? change, bool decisive)
    {
        bool? combined = !decisive;
        foreach (Condition part in parts)
        {
            bool? held = Holds(part, change);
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

    private static bool Happens(EventKind kind, Change change)
    {
        return kind switch
        {
            EventKind.RisingEdge => change.Previous is false && change.Current is true,
            EventKind.FallingEdge => change.Previous is true && change.Current is false,
            EventKind.Changed => change.HadValue && !Equals(change.Previous, change.Current),
            _ => false
        };
    }

    private sealed record Change(string Address, object? Previous, object? Current, bool HadValue);
}
