using DataRelay.Contracts;
using DataRelay.Engine.Diagnostics;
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
// one raised meanwhile starts then. For the same reason a tag that stops
// being read has not changed, and once read again it has only if it holds
// another value than the last one read.
//
// Values that arrived together are all taken in before the condition is
// judged, once: judged one by one, a trigger would start a run past an
// interlock already heard closed and not yet looked at.
//
// Not thread-safe; the runner feeds it one notification at a time.
internal sealed class ConditionWatch
{
    private readonly Condition _condition;
    private readonly Dictionary<string, Watched> _watched;

    // Null until the condition has once been known.
    private bool? _lastKnown;

    public ConditionWatch(Condition condition)
    {
        ArgumentNullException.ThrowIfNull(condition);
        _condition = condition;
        Tags = condition.Tags();
        _watched = Tags.ToDictionary(tag => tag.Address, tag => new Watched(tag.Type), StringComparer.Ordinal);
    }

    // Each tag once, however many times the condition names it.
    public IReadOnlyList<PlcTag> Tags { get; }

    // Throws, with the values taken in, when one of them is no value of its
    // tag's type: the run it starts stops with that error.
    public bool Observe(IReadOnlyList<WatchedValue> heard, bool isFirst)
    {
        ArgumentNullException.ThrowIfNull(heard);

        TransactionException? refused = null;
        foreach (WatchedValue value in heard)
        {
            TransactionException? wrong = _watched[value.Address].Hear(value);
            refused ??= wrong;
        }

        if (refused is not null)
        {
            Remember();
            throw refused;
        }

        bool? now = Holds(_condition, isFirst ? [] : heard);
        bool starts = !isFirst && now == true && _lastKnown == false;

        // The event is over once its notification is: what holds from here
        // is the condition without it. Holding on to it instead would wait
        // for a notification that makes it false, which a server sending
        // only changes never delivers between two changes of one tag.
        Remember();
        return starts;
    }

    private void Remember() => _lastKnown = Holds(_condition, []) ?? _lastKnown;

    // Null when it cannot be known. An event holds only on a tag just heard.
    private bool? Holds(Condition condition, IReadOnlyList<WatchedValue> justHeard)
    {
        return condition switch
        {
            AllOf all => Combined(all.Parts, justHeard, decisive: false),
            AnyOf any => Combined(any.Parts, justHeard, decisive: true),
            NotOf not => !Holds(not.Inner, justHeard),
            Compare compare => _watched[compare.Tag.Address].Value is { } current ? Compares(compare, current) : null,
            Edge edge => justHeard.Any(value => string.Equals(value.Address, edge.Tag.Address, StringComparison.Ordinal)) && _watched[edge.Tag.Address].Happened(edge.Kind),
            _ => false
        };
    }

    // One part that is decisive settles the whole, whatever the others are:
    // a false one an AND, a true one an OR. Without it, one unknown part
    // leaves the whole unknown.
    private bool? Combined(IReadOnlyList<Condition> parts, IReadOnlyList<WatchedValue> justHeard, bool decisive)
    {
        bool? combined = !decisive;
        foreach (Condition part in parts)
        {
            bool? held = Holds(part, justHeard);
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

    // One tag of the condition, and what the last value heard did to it.
    private sealed class Watched(PlcType type)
    {
        private object? _before;
        private object? _lastRead;

        // A value no one can compare with came since the last one read, so
        // the next one read is a change, even the one held before it.
        private bool _anyIsNew;
        private bool _changed;

        // Null while unknown.
        public object? Value { get; private set; }

        // A value the tag's type does not admit, which the protocol carried
        // since its encoding holds it, is watched as unknown, as an unreadable
        // one is, and stops the run it starts with ValueNotConvertible, as it
        // would on becoming a datum.
        public TransactionException? Hear(WatchedValue heard)
        {
            TransactionException? refused =
                heard.Unreadable is { } error ? new TransactionException(error)
                : heard.Value is not null && !type.Admits(heard.Value) ? PlcConvert.NotAdmitted(heard.Address, heard.Value, type)
                : null;

            _before = Value;
            Value = refused is null ? heard.Value : null;
            _changed = Value is not null && (_anyIsNew || (_lastRead is not null && !Equals(_lastRead, Value)));
            _anyIsNew = refused is not null || (_anyIsNew && Value is null);
            _lastRead = Value ?? _lastRead;
            return refused;
        }

        public bool Happened(EventKind kind)
        {
            return kind switch
            {
                EventKind.RisingEdge => _before is false && Value is true,
                EventKind.FallingEdge => _before is true && Value is false,
                EventKind.Changed => _changed,
                _ => false
            };
        }
    }
}
