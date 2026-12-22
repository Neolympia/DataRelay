using DataRelay.Contracts;
using DataRelay.Engine.Validation;

namespace DataRelay.Engine.Programs.Reading;

// The block that calls a stored procedure: its parameters, what they are
// given and what comes back from them. What each parameter's type asks is
// the parameter rules' to say; the block becomes a step only when every
// parameter has become an input or an output of it.
internal static class ExecuteParser
{
    internal static ExecuteStep? ParseExecute(
        ExecuteStepConfig execute,
        ParameterRules parameters,
        int? mostArrayElements,
        string path,
        TimeSpan fallback,
        DataScope scope,
        List<ConfigurationError> errors,
        List<ConfigurationError> warnings)
    {
        int before = errors.Count;
        string procedure = FieldRules.Required(execute.ProcedureName, $"{path}.ProcedureName", errors);
        TimeSpan timeout = BlockRules.Timeout(execute.TimeoutMs, fallback, path, errors);

        IReadOnlyList<ProcedureInputConfig> inputConfigs = execute.Inputs ?? [];
        IReadOnlyList<ProcedureOutputConfig> outputConfigs = execute.Outputs ?? [];
        FieldRules.ReportDuplicates(
            inputConfigs.Select(input => parameters.Named(input?.Parameter)).Concat(outputConfigs.Select(output => parameters.Named(output?.Parameter))),
            path,
            ProgramCodes.DuplicateParameter,
            "parameter",
            errors);

        // Inputs are all taken before the procedure runs, so they see what is
        // above it; outputs land after, so they become data only below it.
        List<ProcedureInput> inputs = [];
        for (int i = 0; i < inputConfigs.Count; i++)
        {
            string at = $"{path}.Inputs[{i}]";
            if (BlockRules.Present(inputConfigs[i], at, ProgramCodes.MissingParameter, "parameter", errors) is not { } config)
            {
                continue;
            }

            string parameter = FieldRules.Required(parameters.Named(config.Parameter), $"{at}.Parameter", errors);
            if (parameters.Read(config.Type, $"{at}.Type", errors) is not { } rule)
            {
                continue;
            }

            ProcedureInput? input = string.IsNullOrWhiteSpace(config.FromPacket)
                ? rule.Input(parameter, config, at, scope, errors, warnings)
                : ParsePacketInput(parameter, config, rule, at, scope, errors, warnings);
            if (input is not null && parameter.Length > 0)
            {
                inputs.Add(input);
            }
        }

        List<ProcedureOutput> outputs = [];
        for (int i = 0; i < outputConfigs.Count; i++)
        {
            string at = $"{path}.Outputs[{i}]";
            if (BlockRules.Present(outputConfigs[i], at, ProgramCodes.MissingParameter, "parameter", errors) is not { } config)
            {
                continue;
            }

            string parameter = FieldRules.Required(parameters.Named(config.Parameter), $"{at}.Parameter", errors);
            if (parameters.Read(config.Type, $"{at}.Type", errors) is not { } rule || parameter.Length == 0)
            {
                continue;
            }

            string? to = string.IsNullOrWhiteSpace(config.To) ? null : config.To.Trim();
            string? toPacket = string.IsNullOrWhiteSpace(config.ToPacket) ? null : config.ToPacket.Trim();
            if (to is not null && toPacket is not null)
            {
                errors.Add(new ConfigurationError(at, ProgramCodes.ExecuteOutputTwice, "An output goes to a named value (To) or becomes a packet (ToPacket), not both."));
                continue;
            }

            string shown = parameters.Shown(parameter);
            OutputDatum? datum = null;
            if (toPacket is not null)
            {
                if (!rule.ReturnsPacket(shown, at, errors))
                {
                    continue;
                }

                scope.AddPacket(toPacket, null, $"{at}.ToPacket", errors);
            }
            else if (to is null)
            {
                warnings.Add(new ConfigurationError(
                    $"{at}.To",
                    ProgramCodes.ExecuteOutputDropped,
                    $"The value of {shown} is not used and is discarded.",
                    new Dictionary<string, object> { ["parameter"] = shown }));
            }
            else
            {
                // An output whose type was not read still names a datum, of
                // no shape, but becomes no step.
                DatumShape? shape = rule.OutputShape(mostArrayElements);
                datum = shape is { } known ? new OutputDatum(to, known) : null;
                scope.Assign(to, shape, $"{at}.To", errors);
            }

            if (rule.Output(parameter, datum, toPacket) is { } output)
            {
                outputs.Add(output);
            }
        }

        bool whole = inputs.Count == inputConfigs.Count && outputs.Count == outputConfigs.Count;
        return errors.Count > before || !whole ? null : new ExecuteStep(procedure, inputs, outputs, timeout);
    }

    // A packet goes to the procedure as one JSON object, whose parameter's
    // type must take it.
    private static ProcedureInput? ParsePacketInput(
        string parameter,
        ProcedureInputConfig config,
        ParameterRule rule,
        string path,
        DataScope scope,
        List<ConfigurationError> errors,
        List<ConfigurationError> warnings)
    {
        string name = config.FromPacket!.Trim();
        if (config.From is not null || config.Value is not null)
        {
            errors.Add(new ConfigurationError(path, ProgramCodes.ExecuteInputOneOf, "An input takes exactly one of: a named value (From), a fixed value (Value) or a packet (FromPacket)."));
            return null;
        }

        if (scope.UsePacket(name, $"{path}.FromPacket", errors) is null)
        {
            return null;
        }

        return rule.PacketInput(parameter, new FromPacket(name), path, errors, warnings);
    }
}
