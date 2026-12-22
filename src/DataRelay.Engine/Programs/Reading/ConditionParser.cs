using DataRelay.Contracts;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Validation;

namespace DataRelay.Engine.Programs.Reading;

// The start condition, built from small blocks. Kept within a depth and a
// number of blocks a person can still read at a glance, and free of an event
// under a NOT: "not a rising edge" holds at every instant but the edge's, and
// would start the run at random.
internal static class ConditionParser
{
    public static Condition? Parse(ConditionConfig? config, PlcRules plc, string path, List<ConfigurationError> errors)
    {
        int before = errors.Count;
        int blocks = 0;
        Condition? condition = Node(config, plc, path, 1, underNot: false, ref blocks, errors);

        if (blocks > ProgramParser.MaxConditionBlocks)
        {
            errors.Add(new ConfigurationError(
                path,
                ProgramCodes.ConditionTooManyBlocks,
                $"A start condition holds at most {ProgramParser.MaxConditionBlocks} blocks; this one has {blocks}.",
                new Dictionary<string, object> { ["max"] = ProgramParser.MaxConditionBlocks, ["count"] = blocks }));
        }

        return errors.Count > before ? null : condition;
    }

    private static Condition? Node(ConditionConfig? config, PlcRules plc, string path, int depth, bool underNot, ref int blocks, List<ConfigurationError> errors)
    {
        if (config is null)
        {
            errors.Add(new ConfigurationError(path, ProgramCodes.ConditionMissing, "A condition is missing."));
            return null;
        }

        blocks++;
        if (depth > ProgramParser.MaxConditionDepth)
        {
            errors.Add(new ConfigurationError(
                path,
                ProgramCodes.ConditionTooDeep,
                $"A start condition nests at most {ProgramParser.MaxConditionDepth} levels deep.",
                new Dictionary<string, object> { ["max"] = ProgramParser.MaxConditionDepth }));
            return null;
        }

        int members = (config.All is null ? 0 : 1) + (config.Any is null ? 0 : 1) + (config.Not is null ? 0 : 1)
            + (config.Compare is null ? 0 : 1) + (config.Event is null ? 0 : 1);
        if (members != 1)
        {
            errors.Add(new ConfigurationError(path, ProgramCodes.ConditionNotOneOf, "A condition is exactly one of All, Any, Not, Compare or Event."));
            return null;
        }

        if (config.All is not null || config.Any is not null)
        {
            bool all = config.All is not null;
            IReadOnlyList<ConditionConfig> parts = config.All ?? config.Any!;
            string partsPath = $"{path}.{(all ? "All" : "Any")}";
            if (parts.Count == 0)
            {
                errors.Add(new ConfigurationError(partsPath, ProgramCodes.ConditionEmptyCombination, "A combination needs at least one condition."));
                return null;
            }

            List<Condition> parsed = [];
            for (int i = 0; i < parts.Count; i++)
            {
                if (Node(parts[i], plc, $"{partsPath}[{i}]", depth + 1, underNot, ref blocks, errors) is { } part)
                {
                    parsed.Add(part);
                }
            }

            return parsed.Count != parts.Count ? null : all ? new AllOf(parsed) : new AnyOf(parsed);
        }

        if (config.Not is not null)
        {
            Condition? inner = Node(config.Not, plc, $"{path}.Not", depth + 1, underNot: true, ref blocks, errors);
            return inner is null ? null : new NotOf(inner);
        }

        return config.Compare is not null
            ? ParseCompare(config.Compare, plc, $"{path}.Compare", errors)
            : ParseEvent(config.Event!, plc, $"{path}.Event", underNot, errors);
    }

    private static Compare? ParseCompare(CompareConfig compare, PlcRules plc, string path, List<ConfigurationError> errors)
    {
        int before = errors.Count;
        PlcTag? tag = ProgramTags.Parse(compare.Tag, plc, $"{path}.Tag", errors);

        if (compare.Is is not { } comparison)
        {
            errors.Add(new ConfigurationError($"{path}.Is", ProgramCodes.ConditionComparisonMissing, "A comparison needs its operator."));
        }
        else if (tag is not null && comparison is not (ComparisonOperator.Equal or ComparisonOperator.NotEqual) && !tag.Type.IsNumber)
        {
            errors.Add(new ConfigurationError(
                $"{path}.Is",
                ProgramCodes.ConditionCompareNeedsNumber,
                $"{comparison} only makes sense on a number, not on {tag.Type}.",
                new Dictionary<string, object> { ["operator"] = comparison.ToString(), ["type"] = tag.Type.Name }));
        }

        object? value = null;
        if (string.IsNullOrWhiteSpace(compare.Value))
        {
            errors.Add(new ConfigurationError($"{path}.Value", ProgramCodes.ConditionCompareNeedsValue, "A comparison needs a value to compare against."));
        }
        else if (tag is not null)
        {
            value = PlcLiteral.Parse(tag.Type, compare.Value, $"{path}.Value", errors);
        }

        return errors.Count > before || tag is null || value is null || compare.Is is not { } known ? null : new Compare(tag, known, value);
    }

    private static Edge? ParseEvent(EventConfig @event, PlcRules plc, string path, bool underNot, List<ConfigurationError> errors)
    {
        int before = errors.Count;
        PlcTag? tag = ProgramTags.Parse(@event.Tag, plc, $"{path}.Tag", errors);

        if (underNot)
        {
            errors.Add(new ConfigurationError(path, ProgramCodes.ConditionEventUnderNot, "An event cannot be placed under Not: it would be true at every instant except its own."));
        }

        if (@event.Is is not { } kind)
        {
            errors.Add(new ConfigurationError($"{path}.Is", ProgramCodes.ConditionEventKindMissing, "An event needs its kind."));
        }
        else if (tag is not null && kind is EventKind.RisingEdge or EventKind.FallingEdge && tag.Type.Form != ValueForm.Bit)
        {
            errors.Add(new ConfigurationError(
                $"{path}.Is",
                ProgramCodes.ConditionEventNeedsBool,
                $"{kind} detects a bit edge and needs a Boolean tag, not {tag.Type}.",
                new Dictionary<string, object> { ["event"] = kind.ToString(), ["type"] = tag.Type.Name }));
        }

        return errors.Count > before || tag is null || @event.Is is not { } known ? null : new Edge(tag, known);
    }
}
