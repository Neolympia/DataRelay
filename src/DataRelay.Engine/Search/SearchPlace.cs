namespace DataRelay.Engine.Search;

// One place a search goes through by address: a network or a range, named as
// SearchSource names it.
public sealed record SearchPlace(SearchSourceKind Kind, string Name, string? Interface);
