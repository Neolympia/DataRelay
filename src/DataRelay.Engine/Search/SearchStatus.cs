namespace DataRelay.Engine.Search;

// A search as it stands: where it looks, the address asked last while it is
// running, and the devices, in the order they were first seen.
public sealed record SearchStatus(
    SearchState State,
    DateTimeOffset Started,
    DateTimeOffset? Ended,
    IReadOnlyList<SearchSource> Sources,
    SearchAttempt? Trying,
    IReadOnlyList<SearchedDevice> Devices);
