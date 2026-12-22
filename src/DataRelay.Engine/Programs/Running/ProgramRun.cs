namespace DataRelay.Engine.Programs.Running;

// The data of one run as it goes down the stack: a value per name, and the
// packets procedures have returned. What each name is - its type, whether it
// is a variable - and what each named read's packet holds is worked out once
// per program, in ProgramShape; a run only carries values.
internal sealed class ProgramRun
{
    private readonly ProgramShape _shape;
    private readonly Dictionary<string, object?> _values = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ReturnedPacket> _returned = new(StringComparer.OrdinalIgnoreCase);

    // Every variable starts from its initial value: nothing crosses from one
    // run to the next.
    public ProgramRun(ProgramShape shape, TransactionProgram program)
    {
        ArgumentNullException.ThrowIfNull(shape);
        ArgumentNullException.ThrowIfNull(program);

        _shape = shape;
        foreach (Variable variable in program.Variables)
        {
            _values[variable.Name] = variable.Initial;
        }
    }

    // A value read or returned, carried to the type of the name it goes to:
    // its own for a new datum, the variable's when it fills one.
    public void Assign(string name, object? value, string what)
    {
        DatumShape shape = _shape.Of(name);
        _values[name] = PlcConvert.ToPlc(value, shape, what, intoTag: false);
    }

    public void Set(SetStep set)
    {
        ArgumentNullException.ThrowIfNull(set);

        DatumShape shape = _shape.Of(set.Variable);
        _values[set.Variable] = set.Source switch
        {
            FromData from => PlcConvert.ToPlc(_values[from.Name], shape.Type, shape.MaxLength, $"'{from.Name}'"),
            Constant constant => constant.Value,
            _ => throw new InvalidOperationException("A set takes a datum or a fixed value.")
        };
    }

    public object? ParameterValue(ProcedureInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        return input.Source switch
        {
            FromTypedData from => Held(input, $"'{from.Name}'", input.Type.ToDatabase(PlcConvert.ForDatabase(_values[from.Name], from.Shape.Type))),
            Constant constant => constant.Value,
            FromPacket packet => Held(input, $"The packet '{packet.Name}'", PacketText(packet.Name)),
            _ => throw new InvalidOperationException("An input takes a named value, a fixed value or a packet.")
        };
    }

    // A value the parameter does not hold stops the run before the
    // database is called, rather than failing in its client or arriving cut
    // short. A fixed value was held when the station was read.
    private static object? Held(ProcedureInput input, string what, object? value) =>
        value is null || input.Type.Holds(value) ? value : throw PlcConvert.NotTaken(what, value, input.Shown);

    public void Receive(ProcedureOutput output, object? value)
    {
        ArgumentNullException.ThrowIfNull(output);

        if (output.ToPacket is { } packet)
        {
            _returned[packet] = PacketJson.ReadObject(value as string, output.Shown);
        }
        else if (output.To is { } to)
        {
            Assign(to.Name, value, output.Shown);
        }
    }

    public object TagValue(WriteTag tag, string? fromPacket)
    {
        ArgumentNullException.ThrowIfNull(tag);

        if (fromPacket is not null && tag.Source is FromData key && _returned.TryGetValue(fromPacket, out ReturnedPacket? returned))
        {
            return PacketJson.Take(returned, key.Name, DatumShape.Of(tag.Tag));
        }

        return tag.Source switch
        {
            FromData data => PlcConvert.ToPlc(_values[data.Name], DatumShape.Of(tag.Tag), $"'{data.Name}'", intoTag: true),
            Constant constant => constant.Value,
            _ => throw new InvalidOperationException("A tag takes a datum or a fixed value.")
        };
    }

    // A packet as the procedure receives it: what a named read holds, in the
    // types the PLC gave, or what an earlier procedure returned, as it was.
    private string PacketText(string name)
    {
        if (_returned.TryGetValue(name, out ReturnedPacket? returned))
        {
            return returned.Text;
        }

        return PacketJson.Write([.. _shape.Packet(name).Select(member => new PacketValue(member, _shape.Of(member).Type, _values[member]))]);
    }
}
