namespace DataRelay.Engine.Search;

// What a person asks of a search, beside this computer's networks, which
// are always searched. Fields holds what they typed for each probe, by the
// probe's name and then by the keys of its fields: kept until the search
// ends and shown to nobody, since a password of reading may be among them.
public sealed record SearchRequest(IReadOnlyList<SearchRange> Ranges, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Fields)
{
    // With SearchRange.MostAddresses in each, what a search can go through
    // before its longest time.
    public const int MostRanges = 8;
}
