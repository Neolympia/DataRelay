using DataRelay.Engine.Pieces;

namespace DataRelay.Testing;

// A bridge that only pairs a protocol with a controller, by their names:
// the test protocol carries a test controller's tags as they are. Its
// sessions warn of nothing unless a test hands it warnings.
public sealed record TestBridge(string Protocol, string Controller) : IBridge
{
    public IReadOnlyList<string> Warnings { get; init; } = [];
}
