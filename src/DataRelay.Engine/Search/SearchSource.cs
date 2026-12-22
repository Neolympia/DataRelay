using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Search;

// One place a search looks in. Name is the network, the range's two
// addresses or the probe's name, empty for the neighbours; Interface the
// network's, as a person knows it. Done of Total counts addresses, or cables
// for a probe; Found the devices seen there, one seen in two counted in
// both. Obstacle is what keeps the probe off the cables, and then nothing is
// done.
public sealed record SearchSource(SearchSourceKind Kind, string Name, string? Interface, int Done, int Total, int Found, ProbeObstacle? Obstacle);
