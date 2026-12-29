using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Programs.Running;

// A start seen on a condition that names more than one tag, still to be
// confirmed. A PLC may sample each tag on its own, in the middle of its
// scan, so the values a watch hears need never have held together: a trigger
// just raised beside an interlock not yet seen closed. The tags compared are
// read again once the start was seen; whatever the PLC set before the trigger
// is then in what it answers. An event is over by then and counts as it was
// heard.
internal sealed class StartRequest(Condition condition, IReadOnlyList<PlcTag> compared, IReadOnlySet<Edge> happened)
{
    // Throws when a value is none of its tag's type, as the watch does.
    public bool Confirmed(IReadOnlyList<object?> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        var held = new Dictionary<string, object?>(StringComparer.Ordinal);
        for (int i = 0; i < compared.Count; i++)
        {
            PlcTag tag = compared[i];
            if (values[i] is { } value && !tag.Type.Admits(value))
            {
                throw PlcConvert.NotAdmitted(tag.Address, value, tag.Type);
            }

            held[tag.Address] = values[i];
        }

        return ConditionLogic.Holds(condition, tag => held[tag.Address], happened.Contains) == true;
    }
}
