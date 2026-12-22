namespace DataRelay.Probes.Snmp;

// The rows of some columns of an agent's tables, as a walk read them: each
// column's values by the index that names their row, the arcs after the
// column's own written with dots.
internal sealed class SnmpTable
{
    private readonly Dictionary<Oid, Dictionary<string, SnmpBinding>> _columns = [];

    public int Count(Oid column) => _columns.TryGetValue(column, out var rows) ? rows.Count : 0;

    public void Add(Oid column, SnmpBinding binding)
    {
        if (!_columns.TryGetValue(column, out var rows))
        {
            rows = [];
            _columns[column] = rows;
        }

        rows[Index(binding.Oid.After(column))] = binding;
    }

    public void AddAll(SnmpTable other)
    {
        foreach ((Oid column, var rows) in other._columns)
        {
            foreach (SnmpBinding binding in rows.Values)
            {
                Add(column, binding);
            }
        }
    }

    // The indexes of a column's rows, in the order the agent gave them.
    public IEnumerable<string> Indexes(Oid column) =>
        _columns.TryGetValue(column, out var rows) ? rows.Keys : [];

    public SnmpBinding? Cell(Oid column, string index) =>
        _columns.TryGetValue(column, out var rows) && rows.TryGetValue(index, out SnmpBinding? binding) ? binding : null;

    private static string Index(ReadOnlySpan<uint> arcs) => string.Join('.', arcs.ToArray());
}
