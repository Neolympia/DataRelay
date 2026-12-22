namespace DataRelay.Engine.Pieces;

// What a protocol's server answered a knock with: the port it answered on,
// and, for each field of the protocol's section whose choices depend on the
// server, by its key, the choices this one offers, in the field's order. A
// field the server did not tell is left out.
public sealed record KnockAnswer(int Port, IReadOnlyDictionary<string, IReadOnlyList<string>> Offered)
{
    // The offers compared by content: a record compares a dictionary by
    // reference.
    public bool Equals(KnockAnswer? other) =>
        other is not null
        && Port == other.Port
        && Offered.Count == other.Offered.Count
        && Offered.All(pair => other.Offered.TryGetValue(pair.Key, out IReadOnlyList<string>? those) && pair.Value.SequenceEqual(those));

    public override int GetHashCode() => HashCode.Combine(Port, Offered.Count);
}
