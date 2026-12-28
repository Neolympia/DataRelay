using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Programs.Reading;

// Whether an execute block still names its procedure's parameters as the
// database declares them. Only what the block names wrongly is an error; a
// parameter the block leaves out may have a default, which a database's
// catalog need not say, so it is a warning. Names match regardless of case,
// as the station file's own check for repeated parameters does; that a
// database whose names are told apart by case agrees is not yet confirmed.
public sealed class SignatureComparison
{
    private readonly IReadOnlyList<ProcedureParameter> _signature;

    // Two names that differ only in case can exist only where the database
    // tells them apart; the first one declared stands for both rather than
    // the comparison failing.
    private readonly Dictionary<string, ProcedureParameter> _declared = new(StringComparer.OrdinalIgnoreCase);

    // Made once for a procedure, however many blocks call it.
    public SignatureComparison(IReadOnlyList<ProcedureParameter> signature)
    {
        ArgumentNullException.ThrowIfNull(signature);
        _signature = signature;
        foreach (ProcedureParameter parameter in signature)
        {
            _declared.TryAdd(parameter.Name, parameter);
        }
    }

    // The errors first, then the parameters left out: found as they are
    // read, so whoever has enough of them stops there.
    public IEnumerable<SignatureFinding> Compare(ExecuteStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        return WrongIn(step).Concat(OmittedBy(step));
    }

    private IEnumerable<SignatureFinding> WrongIn(ExecuteStep step)
    {
        foreach ((string name, ParameterType type, bool isOutput) in step.Inputs.Select(input => (input.Parameter, input.Type, false))
            .Concat(step.Outputs.Select(output => (output.Parameter, output.Type, true))))
        {
            if (!_declared.TryGetValue(name, out ProcedureParameter? parameter))
            {
                yield return new SignatureFinding(SignatureMismatch.UnknownParameter, name, null);
                continue;
            }

            if (parameter.Type is null)
            {
                yield return new SignatureFinding(SignatureMismatch.UnsupportedType, name, parameter);
            }
            else if (parameter.Type != type)
            {
                yield return new SignatureFinding(SignatureMismatch.TypeDiffers, name, parameter);
            }

            if (parameter.IsOutput != isOutput)
            {
                yield return new SignatureFinding(SignatureMismatch.DirectionDiffers, name, parameter);
            }
        }
    }

    private IEnumerable<SignatureFinding> OmittedBy(ExecuteStep step)
    {
        HashSet<string> named = new(step.Inputs.Select(input => input.Parameter).Concat(step.Outputs.Select(output => output.Parameter)), StringComparer.OrdinalIgnoreCase);
        foreach (ProcedureParameter parameter in _signature.Where(parameter => !named.Contains(parameter.Name)))
        {
            yield return new SignatureFinding(SignatureMismatch.ParameterOmitted, parameter.Name, parameter);
        }
    }
}
