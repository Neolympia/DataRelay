using System.Diagnostics.CodeAnalysis;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Validation;

namespace DataRelay.Engine.Programs;

// A transaction that has cleared validation: its condition is well formed,
// every datum is given a value above where it is used, every type meets a
// type it fits, and every literal is already converted. Nothing downstream
// re-checks any of it. OverclockMs, when set, is one of
// the protocol's IPlcProtocol.OverclockIntervals.
public sealed record TransactionProgram(
    string Name,
    Condition Start,
    IReadOnlyList<Variable> Variables,
    IReadOnlyList<ProgramStep> Steps,
    ProgramEnd? End,
    int? OverclockMs = null)
{
    public bool Equals(TransactionProgram? other)
    {
        return other is not null
            && Name == other.Name
            && OverclockMs == other.OverclockMs
            && Start.Equals(other.Start)
            && Variables.SequenceEqual(other.Variables)
            && Steps.SequenceEqual(other.Steps)
            && Equals(End, other.End);
    }

    public override int GetHashCode() => HashCode.Combine(Name, Steps.Count);
}

public sealed record Variable(string Name, PlcType Type, int? MaxLength, object Initial);

// Each answer is optional; the ones present address distinct nodes.
public sealed record ProgramEnd(PlcTag? Done, PlcTag? Error, PlcTag? ErrorCode, PlcTag? ErrorMessage, IReadOnlyList<Reset> Resets)
{
    public bool Equals(ProgramEnd? other)
    {
        return other is not null
            && Equals(Done, other.Done)
            && Equals(Error, other.Error)
            && Equals(ErrorCode, other.ErrorCode)
            && Equals(ErrorMessage, other.ErrorMessage)
            && Resets.SequenceEqual(other.Resets);
    }

    public override int GetHashCode() => Resets.Count;

    // Whether the PLC hears anything at all when the run is over.
    public bool Answers => Done is not null || Error is not null || ErrorCode is not null || ErrorMessage is not null;
}

public sealed record Reset(PlcTag Tag, object Value);

// Warnings do not stop a program from being applied: a datum read and never
// used, an output nobody takes, an end that tells the PLC nothing.
public sealed record ProgramParseResult(
    TransactionProgram? Program,
    IReadOnlyList<ConfigurationError> Errors,
    IReadOnlyList<ConfigurationError> Warnings)
{
    [MemberNotNullWhen(true, nameof(Program))]
    public bool Succeeded => Program is not null;
}
