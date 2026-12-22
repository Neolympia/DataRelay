using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Programs.Reading;

// One way an execute block and its procedure disagree. Parameter is the name
// as the block writes it, or as the procedure declares it for one the block
// leaves out; Declared is the procedure's parameter, null when it has none by
// that name.
public sealed record SignatureFinding(SignatureMismatch Mismatch, string Parameter, ProcedureParameter? Declared)
{
    public bool IsError => Mismatch != SignatureMismatch.ParameterOmitted;
}

public enum SignatureMismatch
{
    UnknownParameter,
    TypeDiffers,
    UnsupportedType,
    DirectionDiffers,
    ParameterOmitted
}
