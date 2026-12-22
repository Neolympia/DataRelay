using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Programs;

// The blocks between the start and the end, in the order they run. Lists are
// compared by content, for the same reason as in Condition.
public abstract record ProgramStep(TimeSpan Timeout);

public sealed record ReadStep(string Name, IReadOnlyList<ReadTag> Tags, TimeSpan Timeout) : ProgramStep(Timeout)
{
    public bool Equals(ReadStep? other) => other is not null && Name == other.Name && Timeout == other.Timeout && Tags.SequenceEqual(other.Tags);

    public override int GetHashCode() => HashCode.Combine(Name, Tags.Count);
}

public sealed record ReadTag(string As, PlcTag Tag);

public sealed record ExecuteStep(string Procedure, IReadOnlyList<ProcedureInput> Inputs, IReadOnlyList<ProcedureOutput> Outputs, TimeSpan Timeout)
    : ProgramStep(Timeout)
{
    public bool Equals(ExecuteStep? other)
    {
        return other is not null
            && Procedure == other.Procedure
            && Timeout == other.Timeout
            && Inputs.SequenceEqual(other.Inputs)
            && Outputs.SequenceEqual(other.Outputs);
    }

    public override int GetHashCode() => HashCode.Combine(Procedure, Inputs.Count, Outputs.Count);
}

// A value from a datum comes as FromTypedData, with the datum's type: it goes
// to the database in its form, found once when the program is built rather
// than at every run. Shown is the parameter's name as the database's own
// messages write it, which only its provider knows, for a run's messages.
public sealed record ProcedureInput(string Parameter, string Shown, ParameterType Type, IInputSource Source);

// To is the datum the value goes to, ToPacket the packet a JSON object
// becomes; both are null for an output whose value nobody takes. Shown is
// the parameter's name as an input's is.
public sealed record ProcedureOutput(string Parameter, string Shown, ParameterType Type, OutputDatum? To, string? ToPacket = null);

// A datum an output fills, with the shape the parser gave it.
public sealed record OutputDatum(string Name, DatumShape Shape);

// A set is instantaneous and has nothing to wait for.
public sealed record SetStep(string Variable, ValueSource Source) : ProgramStep(TimeSpan.Zero);

// With FromPacket set, each tag's source is FromData naming the key it takes
// from that packet.
public sealed record WriteStep(string Name, IReadOnlyList<WriteTag> Tags, TimeSpan Timeout, string? FromPacket = null) : ProgramStep(Timeout)
{
    public bool Equals(WriteStep? other) =>
        other is not null && Name == other.Name && Timeout == other.Timeout && FromPacket == other.FromPacket && Tags.SequenceEqual(other.Tags);

    public override int GetHashCode() => HashCode.Combine(Name, Tags.Count);
}

public sealed record WriteTag(PlcTag Tag, ValueSource Source);
