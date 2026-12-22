using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Programs.Reading;

// Whether an execute block still names its procedure's parameters as the
// database declares them. Only what the block names wrongly is an error; a
// parameter the block leaves out may have a default, which a database's
// catalog need not say, so it is a warning. Names match regardless of case,
// as the station file's own check for repeated parameters does; that a
// database whose names are told apart by case agrees is not yet confirmed.
public static class SignatureComparison
{
    public static IReadOnlyList<SignatureFinding> Compare(IReadOnlyList<ProcedureParameter> signature, ExecuteStep step)
    {
        ArgumentNullException.ThrowIfNull(signature);
        ArgumentNullException.ThrowIfNull(step);

        // Two names that differ only in case can exist only where the
        // database tells them apart; the first one declared stands for both
        // rather than the comparison failing.
        Dictionary<string, ProcedureParameter> declared = new(StringComparer.OrdinalIgnoreCase);
        foreach (ProcedureParameter parameter in signature)
        {
            declared.TryAdd(parameter.Name, parameter);
        }

        List<SignatureFinding> findings = [];

        foreach ((string name, ParameterType type, bool isOutput) in step.Inputs.Select(input => (input.Parameter, input.Type, false))
            .Concat(step.Outputs.Select(output => (output.Parameter, output.Type, true))))
        {
            if (!declared.TryGetValue(name, out ProcedureParameter? parameter))
            {
                findings.Add(new SignatureFinding(SignatureMismatch.UnknownParameter, name, null));
                continue;
            }

            if (parameter.Type is null)
            {
                findings.Add(new SignatureFinding(SignatureMismatch.UnsupportedType, name, parameter));
            }
            else if (parameter.Type != type)
            {
                findings.Add(new SignatureFinding(SignatureMismatch.TypeDiffers, name, parameter));
            }

            if (parameter.IsOutput != isOutput)
            {
                findings.Add(new SignatureFinding(SignatureMismatch.DirectionDiffers, name, parameter));
            }
        }

        HashSet<string> named = new(step.Inputs.Select(input => input.Parameter).Concat(step.Outputs.Select(output => output.Parameter)), StringComparer.OrdinalIgnoreCase);
        findings.AddRange(signature
            .Where(parameter => !named.Contains(parameter.Name))
            .Select(parameter => new SignatureFinding(SignatureMismatch.ParameterOmitted, parameter.Name, parameter)));

        return findings;
    }
}
