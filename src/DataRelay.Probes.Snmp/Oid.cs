using System.Globalization;

namespace DataRelay.Probes.Snmp;

// An object identifier, the name of one value an agent holds: its arcs in
// order, compared arc by arc, the order GetNext walks a table in.
internal sealed class Oid : IComparable<Oid>, IEquatable<Oid>
{
    // RFC 2578 allows 128 arcs; a longer one in an answer is a broken agent.
    public const int MostArcs = 128;

    private readonly uint[] _arcs;

    public Oid(params uint[] arcs)
    {
        if (arcs.Length is < 2 or > MostArcs || arcs[0] > 2 || (arcs[0] < 2 && arcs[1] > 39))
        {
            throw new FormatException("An object identifier has from 2 to 128 arcs, the first 0, 1 or 2.");
        }

        _arcs = arcs;
    }

    public ReadOnlySpan<uint> Arcs => _arcs;

    public static Oid Parse(string text) =>
        new([.. text.Split('.').Select(arc => uint.Parse(arc, NumberStyles.None, CultureInfo.InvariantCulture))]);

    public Oid Then(params uint[] arcs) => new([.. _arcs, .. arcs]);

    // Whether this names a row of the column's table.
    public bool IsUnder(Oid column) =>
        _arcs.Length > column._arcs.Length && _arcs.AsSpan(0, column._arcs.Length).SequenceEqual(column._arcs);

    // The arcs after a column's own, which name a row of its table.
    public uint[] After(Oid column) => _arcs[column._arcs.Length..];

    public int CompareTo(Oid? other)
    {
        if (other is null)
        {
            return 1;
        }

        int common = Math.Min(_arcs.Length, other._arcs.Length);
        for (int i = 0; i < common; i++)
        {
            int arc = _arcs[i].CompareTo(other._arcs[i]);
            if (arc != 0)
            {
                return arc;
            }
        }

        return _arcs.Length.CompareTo(other._arcs.Length);
    }

    public bool Equals(Oid? other) => other is not null && _arcs.AsSpan().SequenceEqual(other._arcs);

    public override bool Equals(object? obj) => Equals(obj as Oid);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.AddBytes(System.Runtime.InteropServices.MemoryMarshal.AsBytes(_arcs.AsSpan()));
        return hash.ToHashCode();
    }

    public override string ToString() => string.Join('.', _arcs);
}
