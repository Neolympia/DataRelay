namespace DataRelay.Engine.Programs.Running;

// What a program's names are, worked out once from the program rather than
// on every run.
internal sealed class ProgramShape
{
    private readonly Dictionary<string, DatumShape> _data = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IReadOnlyList<string>> _packets = new(StringComparer.OrdinalIgnoreCase);

    public ProgramShape(TransactionProgram program)
    {
        ArgumentNullException.ThrowIfNull(program);

        foreach (Variable variable in program.Variables)
        {
            _data[variable.Name] = new DatumShape(variable.Type, variable.MaxLength);
        }

        foreach (ProgramStep step in program.Steps)
        {
            if (step is ReadStep read)
            {
                foreach (ReadTag tag in read.Tags)
                {
                    _data.TryAdd(tag.As, DatumShape.Of(tag.Tag));
                }

                if (read.Name.Length > 0)
                {
                    _packets[read.Name] = [.. read.Tags.Select(tag => tag.As)];
                }
            }
            else if (step is ExecuteStep execute)
            {
                foreach (OutputDatum datum in execute.Outputs.Select(output => output.To).OfType<OutputDatum>())
                {
                    _data.TryAdd(datum.Name, datum.Shape);
                }
            }
        }
    }

    public DatumShape Of(string name) => _data[name];

    public IReadOnlyList<string> Packet(string name) => _packets[name];
}
