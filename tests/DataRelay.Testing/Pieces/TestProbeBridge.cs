using DataRelay.Engine.Pieces;

namespace DataRelay.Testing;

// A probe's bridge that only pairs a probe with a controller, by their names.
public sealed record TestProbeBridge(string Probe, string Controller) : IProbeBridge;
