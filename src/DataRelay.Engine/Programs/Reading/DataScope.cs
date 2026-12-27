using DataRelay.Engine.Validation;

namespace DataRelay.Engine.Programs.Reading;

// What the blocks above a point in the stack have given a value to. Walking
// the stack from the top, a block may use only what is already here, which is
// the whole of the rule that replaces a fixed order of blocks.
internal sealed class DataScope
{
    private readonly Dictionary<string, Datum> _data = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Packet> _packets = new(StringComparer.OrdinalIgnoreCase);

    public IEnumerable<Datum> Unused => _data.Values.Where(datum => !datum.Used);

    public void Declare(Variable variable)
    {
        _data[variable.Name] = new VariableDatum(variable.Name, new DatumShape(variable.Type, variable.MaxLength));
    }

    public bool TryUse(string name, out Datum datum)
    {
        if (_data.TryGetValue(name, out Datum? found))
        {
            found.Used = true;
            datum = found;
            return true;
        }

        datum = null!;
        return false;
    }

    // A packet from a read knows what it holds; one a procedure returns holds
    // whatever the procedure put in it, known only as the run goes.
    // Two of its tags may fill one variable, which it then holds once.
    public void AddPacket(string name, IReadOnlyList<Datum>? contents, string path, ErrorList errors)
    {
        if (_packets.TryGetValue(name, out Packet? existing))
        {
            errors.Add(new ConfigurationError(
                path,
                ProgramCodes.ScopePacketTaken,
                $"Packet '{name}' already comes from {existing.Path}; give this one another name.",
                new Dictionary<string, object> { ["name"] = name, ["where"] = existing.Path }));
            return;
        }

        _packets[name] = new Packet(
            name,
            contents?.DistinctBy(datum => datum.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(datum => datum.Name, StringComparer.OrdinalIgnoreCase),
            path);
    }

    // Using a packet uses every datum in it: they all reach the procedure.
    // One that no block above made is refused at path.
    public Packet? UsePacket(string name, string path, ErrorList errors)
    {
        if (!_packets.TryGetValue(name, out Packet? found))
        {
            errors.Add(new ConfigurationError(
                path,
                ProgramCodes.PacketUnknown,
                $"There is no packet '{name}' here; only a named read or a procedure's output above makes one.",
                new Dictionary<string, object> { ["name"] = name }));
            return null;
        }

        if (found.Contents is { } contents)
        {
            foreach (Datum datum in contents.Values)
            {
                datum.Used = true;
            }
        }

        return found;
    }

    public Datum? Find(string name) => _data.GetValueOrDefault(name);

    // A name becomes a new datum, or fills the variable it names when the
    // value is of a kind the variable can hold. Anything else given a value
    // twice would leave the blocks below guessing which value they get. A
    // value of a shape not known fills any variable.
    public void Assign(string name, DatumShape? assigned, string path, ErrorList errors)
    {
        if (!_data.TryGetValue(name, out Datum? existing))
        {
            _data[name] = new Datum(name, assigned, path);
            return;
        }

        if (existing is not VariableDatum variable)
        {
            errors.Add(new ConfigurationError(
                path,
                ProgramCodes.ScopeNameTaken,
                $"'{name}' already has a value from {existing.Path}; give this one another name, or declare '{name}' as a variable.",
                new Dictionary<string, object> { ["name"] = name, ["where"] = existing.Path ?? string.Empty }));
        }
        else if (assigned is not { } shape)
        {
            return;
        }
        else if (shape.Kind.IsArray)
        {
            errors.Add(new ConfigurationError(
                path,
                ProgramCodes.ScopeVariableCannotHoldArray,
                $"Variable '{name}' is {variable.Declared.Text} and cannot hold an array.",
                new Dictionary<string, object> { ["name"] = name, ["type"] = variable.Declared.Text }));
        }
        else if (!DataTypes.Fits(shape.Kind, variable.Declared.Kind))
        {
            errors.Add(new ConfigurationError(
                path,
                ProgramCodes.ScopeVariableCannotHold,
                $"Variable '{name}' is {variable.Declared.Text} and cannot hold {DataTypes.Describe(shape.Kind)}.",
                new Dictionary<string, object> { ["name"] = name, ["type"] = variable.Declared.Text, ["family"] = shape.Kind.Family.ToString() }));
        }
    }
}

// Contents is null for a packet whose keys only the procedure knows.
internal sealed record Packet(string Name, Dictionary<string, Datum>? Contents, string Path);

// A name a block above gives a value, at Path; a procedure's output whose
// type was not read has no shape.
internal record Datum(string Name, DatumShape? Shape, string? Path)
{
    public bool Used { get; set; }
}

// A declared variable, whose shape is always known.
internal sealed record VariableDatum(string Name, DatumShape Declared) : Datum(Name, Declared, Path: null);
