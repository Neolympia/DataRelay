namespace DataRelay.Engine.Pieces;

// One field of a piece's section as a person sets it on the page, or of
// what a probe asks for a search (IDeviceProbe.Fields), so the page holds no
// copy of what a piece says. Key is as the file writes it; Label and Hint
// are keys of texts on the page, Hint null when the label says it all.
// Choices are the values it takes, none when it is typed; Unset is what the
// piece reads when the file leaves it out, which the page shows as written.
// Protection says how well each choice protects the link, for a field that
// chooses it, and is null for any other.
public sealed record SectionField(
    string Key, string Label, string? Hint, IReadOnlyList<string> Choices, string Unset, IReadOnlyDictionary<string, ProtectionLevel>? Protection = null)
{
    // Where a problem with it is named, in the section at that path: the
    // path names a field as the engine's paths do, its first letter
    // capitalised.
    public string PathIn(string section) => $"{section}.{char.ToUpperInvariant(Key[0])}{Key[1..]}";
}
