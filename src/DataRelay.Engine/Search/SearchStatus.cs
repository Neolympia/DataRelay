namespace DataRelay.Engine.Search;

// A search as it stands: where it looks, the address asked last while it is
// running, and the devices, in the order they were first seen. LeftOut says
// that more was seen than a search keeps, so a device may be missing.
public sealed record SearchStatus(
    SearchState State,
    DateTimeOffset Started,
    DateTimeOffset? Ended,
    IReadOnlyList<SearchSource> Sources,
    SearchAttempt? Trying,
    IReadOnlyList<SearchedDevice> Devices,
    bool LeftOut);
