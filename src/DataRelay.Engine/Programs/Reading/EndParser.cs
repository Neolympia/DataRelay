using DataRelay.Contracts;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Validation;

namespace DataRelay.Engine.Programs.Reading;

// How a transaction ends: the tags that tell the PLC it went well or not,
// each optional and each held to the type the PLC reads it as.
internal static class EndParser
{
    internal static ProgramEnd? ParseEnd(EndConfig? config, PlcRules plc, string path, List<ConfigurationError> errors, List<ConfigurationError> warnings)
    {
        const string Unanswered = "Nothing tells the PLC when the run is over or whether it went wrong.";
        if (config is null)
        {
            warnings.Add(new ConfigurationError(path, ProgramCodes.EndUnanswered, Unanswered));
            return null;
        }

        int before = errors.Count;
        PlcTag? done = Optional(config.Done, plc, $"{path}.Done", ProgramCodes.EndMustBeBool, "Boolean", type => type.Form == ValueForm.Bit, errors);
        PlcTag? error = Optional(config.Error, plc, $"{path}.Error", ProgramCodes.EndMustBeBool, "Boolean", type => type.Form == ValueForm.Bit, errors);
        PlcTag? code = Optional(config.ErrorCode, plc, $"{path}.ErrorCode", ProgramCodes.EndMustBeInteger32, "an integer of 32 bits or more", type => type.HoldsErrorCode, errors);
        PlcTag? message = Optional(config.ErrorMessage, plc, $"{path}.ErrorMessage", ProgramCodes.EndMustBeText, "a string", type => type.Form == ValueForm.Text, errors);

        PlcTag?[] answers = [done, error, code, message];
        FieldRules.ReportDuplicates(answers.OfType<PlcTag>().Select(tag => tag.Address), path, ProgramCodes.DuplicateAddress, "tag address", errors);

        List<Reset> resets = [];
        IReadOnlyList<ResetConfig> resetConfigs = config.Reset ?? [];
        for (int i = 0; i < resetConfigs.Count; i++)
        {
            string at = $"{path}.Reset[{i}]";
            if (BlockRules.Present(resetConfigs[i], at, ProgramCodes.MissingReset, "reset", errors) is not { } reset)
            {
                continue;
            }

            PlcTag? tag = ProgramTags.Parse(reset.Address, reset.Type, reset.MaxLength, plc, at, errors);
            if (tag is null)
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(reset.Value))
            {
                errors.Add(new ConfigurationError($"{at}.Value", ProgramCodes.EndResetNeedsValue, "A reset needs the value to put back."));
            }
            else if (PlcLiteral.Parse(tag.Type, reset.Value, $"{at}.Value", errors) is { } value)
            {
                resets.Add(new Reset(tag, value));
            }
        }

        if (errors.Count > before)
        {
            return null;
        }

        var end = new ProgramEnd(done, error, code, message, resets);
        if (!end.Answers)
        {
            warnings.Add(new ConfigurationError(path, ProgramCodes.EndUnanswered, Unanswered));
        }

        return end;
    }

    internal static PlcTag? Optional(TagConfig? config, PlcRules plc, string path, string code, string expected, Func<PlcType, bool> accepts, List<ConfigurationError> errors)
    {
        if (config is null)
        {
            return null;
        }

        PlcTag? tag = ProgramTags.Parse(config, plc, path, errors);
        if (tag is not null && !accepts(tag.Type))
        {
            errors.Add(new ConfigurationError(
                $"{path}.Type",
                code,
                $"This tag must be {expected}, not {tag.Type}.",
                new Dictionary<string, object> { ["type"] = tag.Type.Name }));
            return null;
        }

        return tag;
    }
}
