using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Search;

// A device as one probe saw it once, and where the search was looking: the
// index of that source, whose Found counts it.
internal sealed record Sighting(FoundDevice Device, string Probe, int Rank, int Source)
{
    public bool IsNeighbour => Device.NeighbourOf is not null;
}
