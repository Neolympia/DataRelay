using System.Globalization;
using DataRelay.Contracts;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Validation;

namespace DataRelay.Engine.Programs.Reading;

// Turns a transaction written as blocks into a program that cannot hold a
// mistake: the start condition is well formed, every datum is given a value
// above where it is used, values meet types they fit, and literals are
// converted. Like the station parser it reports everything at once. What does
// not stop a program from running - a datum read and never used, an output
// nobody takes, an end that tells the PLC nothing - comes back as a warning.
// A block that becomes no step, as an execute block whose parameters' types
// were not read, leaves no program, though everything else is checked.
public static class ProgramParser
{
    // Ceilings for one transaction, generous for what a line needs and there
    // so that a mistaken file cannot ask the engine for something absurd.
    // Procedures have no ceiling of their own: each runs in a block of its
    // own, so this one bounds them too.
    public const int MaxSteps = 64;

    // The engine itself carries many more single tags (90 000 each way were
    // tried), but each costs a node, and a large table of one type moves far
    // faster as one array tag. The ceiling keeps the slow form short and every
    // tag a row the editor can draw.
    public const int MaxTags = 4096;

    public const int MaxVariables = 256;
    public const int MaxConditionDepth = 8;
    public const int MaxConditionBlocks = 64;

    // The longest a run may take when every block and write runs to its
    // timeout. A transaction that can last a minute is already an anomaly on
    // a line, and the ceiling keeps stopping the engine, which waits for the
    // runs in flight, well inside what a service manager allows.
    public static readonly TimeSpan MaxRun = TimeSpan.FromMinutes(1);

    internal static ProgramParseResult Parse(TransactionConfig config, PlcRules plc, ParameterRules parameters, PhaseTimeouts defaults, string path)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(plc);
        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentNullException.ThrowIfNull(defaults);

        List<ConfigurationError> errors = [];
        List<ConfigurationError> warnings = [];
        var scope = new DataScope();

        string name = FieldRules.Required(config.Name, $"{path}.Name", errors);
        Condition? start = null;
        if (config.Start is null)
        {
            errors.Add(new ConfigurationError($"{path}.Start", ProgramCodes.ProgramStartMissing, "A transaction needs a start condition."));
        }
        else
        {
            start = ConditionParser.Parse(config.Start, plc, $"{path}.Start", errors);
        }

        List<Variable> variables = ParseVariables(config.Variables, plc, $"{path}.Variables", scope, errors);
        List<ProgramStep> steps = ParseSteps(config.Steps, plc, parameters, $"{path}.Steps", defaults, scope, errors, warnings);
        ProgramEnd? end = EndParser.ParseEnd(config.End, plc, $"{path}.End", errors, warnings);

        // The intervals are the protocol's: without one known, unread.
        if (config.Overclock is int overclock && plc.OverclockIntervals is { } intervals && !intervals.Contains(overclock))
        {
            errors.Add(intervals.Count == 0
                ? new ConfigurationError(
                    $"{path}.Overclock",
                    ProgramCodes.ProgramOverclockNotOffered,
                    "The station's protocol does not support cyclic reading; leave Overclock off.")
                : new ConfigurationError(
                    $"{path}.Overclock",
                    ProgramCodes.ProgramOverclockNotAllowed,
                    $"Overclock reads at one of these intervals, in milliseconds: {string.Join(", ", intervals)}; not {overclock}.",
                    new Dictionary<string, object> { ["allowed"] = string.Join(", ", intervals), ["value"] = overclock }));
        }

        // Over the blocks that became steps: one left out only shortens the
        // sum, so a run found too long is too long.
        if (errors.Count == 0)
        {
            CheckLongestRun(steps, end, defaults.Write, path, errors);
        }

        foreach (Datum unused in scope.Unused)
        {
            warnings.Add(new ConfigurationError(
                unused.Path ?? $"{path}.Variables",
                ProgramCodes.ProgramUnusedValue,
                $"'{unused.Name}' is given a value but never used.",
                new Dictionary<string, object> { ["name"] = unused.Name }));
        }

        // A block that became no step, as one whose parameters' types were
        // not read, leaves no program to build.
        return errors.Count > 0 || steps.Count != (config.Steps?.Count ?? 0)
            ? new ProgramParseResult(null, errors, warnings)
            : new ProgramParseResult(new TransactionProgram(name, start!, variables, steps, end, config.Overclock), errors, warnings);
    }

    private static List<Variable> ParseVariables(IReadOnlyList<VariableConfig>? configs, PlcRules plc, string path, DataScope scope, List<ConfigurationError> errors)
    {
        List<Variable> variables = [];
        if (configs is null)
        {
            return variables;
        }

        if (configs.Count > MaxVariables)
        {
            errors.Add(new ConfigurationError(
                path,
                ProgramCodes.ProgramTooManyVariables,
                $"A transaction holds at most {MaxVariables} variables.",
                new Dictionary<string, object> { ["max"] = MaxVariables }));
            return variables;
        }

        FieldRules.ReportDuplicates(configs.Select(variable => variable?.Name ?? string.Empty), path, ProgramCodes.DuplicateVariableName, "variable name", errors);
        for (int i = 0; i < configs.Count; i++)
        {
            string at = $"{path}[{i}]";
            if (BlockRules.Present(configs[i], at, ProgramCodes.MissingVariable, "variable", errors) is not { } config)
            {
                continue;
            }

            int before = errors.Count;
            string name = FieldRules.Required(config.Name, $"{at}.Name", errors);
            PlcType? type = ProgramTags.ParseType(config.Type, plc, $"{at}.Type", errors);
            if (type is not null)
            {
                ProgramTags.CheckLength(type, config.MaxLength, plc, at, errors);
            }

            object? initial = null;
            if (errors.Count == before && type is not null)
            {
                initial = string.IsNullOrEmpty(config.Initial)
                    ? DefaultOf(type, $"{at}.Initial", errors)
                    : PlcLiteral.Parse(type, config.Initial, $"{at}.Initial", errors);
            }

            if (errors.Count == before && type is not null && initial is not null)
            {
                var variable = new Variable(name, type, config.MaxLength, initial);
                variables.Add(variable);
                scope.Declare(variable);
            }
        }

        return variables;
    }

    private static List<ProgramStep> ParseSteps(
        IReadOnlyList<StepConfig>? configs,
        PlcRules plc,
        ParameterRules parameters,
        string path,
        PhaseTimeouts defaults,
        DataScope scope,
        List<ConfigurationError> errors,
        List<ConfigurationError> warnings)
    {
        List<ProgramStep> steps = [];
        if (configs is null || configs.Count == 0)
        {
            return steps;
        }

        if (configs.Count > MaxSteps)
        {
            errors.Add(new ConfigurationError(
                path,
                ProgramCodes.ProgramTooManySteps,
                $"A transaction holds at most {MaxSteps} blocks between its start and its end.",
                new Dictionary<string, object> { ["max"] = MaxSteps }));
            return steps;
        }

        int tags = configs.Sum(step => (step?.Read?.Tags?.Count ?? 0) + (step?.Write?.Tags?.Count ?? 0));
        if (tags > MaxTags)
        {
            errors.Add(new ConfigurationError(
                path,
                ProgramCodes.ProgramTooManyTags,
                string.Create(CultureInfo.InvariantCulture, $"A transaction reads and writes at most {MaxTags:N0} tags; this one names {tags:N0}."),
                new Dictionary<string, object> { ["max"] = MaxTags, ["count"] = tags }));
            return steps;
        }

        for (int i = 0; i < configs.Count; i++)
        {
            string at = $"{path}[{i}]";
            StepConfig? config = configs[i];
            int members = config is null ? 0
                : (config.Read is null ? 0 : 1) + (config.Execute is null ? 0 : 1) + (config.Set is null ? 0 : 1) + (config.Write is null ? 0 : 1);
            if (members != 1)
            {
                errors.Add(new ConfigurationError(at, ProgramCodes.ProgramBlockNotOneOf, "A block is exactly one of Read, Execute, Set or Write."));
                continue;
            }

            ProgramStep? step = config!.Read is not null ? ReadWriteParser.ParseRead(config.Read, plc, $"{at}.Read", defaults.Read, scope, errors)
                : config.Execute is not null ? ExecuteParser.ParseExecute(config.Execute, parameters, plc.MostArrayElements, $"{at}.Execute", defaults.Execute, scope, errors, warnings)
                : config.Set is not null ? ParseSet(config.Set, $"{at}.Set", scope, errors)
                : ReadWriteParser.ParseWrite(config.Write!, plc, $"{at}.Write", defaults.Write, scope, errors);

            if (step is not null)
            {
                steps.Add(step);
            }
        }

        return steps;
    }

    private static SetStep? ParseSet(SetStepConfig set, string path, DataScope scope, List<ConfigurationError> errors)
    {
        int before = errors.Count;
        string name = FieldRules.Required(set.Variable, $"{path}.Variable", errors);
        if (name.Length == 0)
        {
            return null;
        }

        if (!scope.TryUse(name, out Datum found) || found is not VariableDatum variable)
        {
            errors.Add(new ConfigurationError(
                $"{path}.Variable",
                ProgramCodes.ProgramNotDeclared,
                $"'{name}' is not a declared variable.",
                new Dictionary<string, object> { ["name"] = name }));
            return null;
        }

        ValueSource? source = BlockRules.ParseSource<ValueSource>(
            set.From,
            set.Value,
            path,
            scope,
            errors,
            shape => DataTypes.Fits(shape.Kind, variable.Declared.Kind),
            text => PlcLiteral.Of(variable.Declared.Type, text),
            SourceTarget.Variable(variable.Declared.Type),
            datum => new FromData(datum.Name),
            constant => constant);

        return errors.Count > before || source is null ? null : new SetStep(variable.Name, source);
    }

    // A variable starts every run from its initial value; left out, that is
    // the type's zero. Types with no literal form yet cannot be variables.
    private static object? DefaultOf(PlcType type, string path, List<ConfigurationError> errors)
    {
        string text = type.Form switch
        {
            ValueForm.Bit => "false",
            ValueForm.Character => " ",
            ValueForm.Text => string.Empty,
            _ => "0"
        };

        if (PlcLiteral.Of(type, text) is { } value)
        {
            return value;
        }

        errors.Add(new ConfigurationError(
            path,
            ProgramCodes.ProgramVariableTypeUnsupported,
            $"Variables of type {type} are not supported yet.",
            new Dictionary<string, object> { ["type"] = type.Name }));
        return null;
    }

    // The answer is cleared before the first block and written after the
    // last, both under the station's write timeout.
    private static void CheckLongestRun(List<ProgramStep> steps, ProgramEnd? end, TimeSpan answerTimeout, string path, List<ConfigurationError> errors)
    {
        TimeSpan longest = steps.Aggregate(TimeSpan.Zero, (sum, step) => sum + step.Timeout);
        if (end is { Answers: true })
        {
            longest += answerTimeout;
        }

        if (end is not null && (end.Answers || end.Resets.Count > 0))
        {
            longest += answerTimeout;
        }

        if (longest > MaxRun)
        {
            errors.Add(new ConfigurationError(
                path,
                ProgramCodes.ProgramRunTooLong,
                $"With every block and the answer to the PLC running to its timeout, a run could last {longest.TotalSeconds:0.###} s; at most {MaxRun.TotalSeconds:0} s is allowed.",
                new Dictionary<string, object> { ["seconds"] = Math.Round(longest.TotalSeconds, 3), ["max"] = Math.Round(MaxRun.TotalSeconds) }));
        }
    }
}
