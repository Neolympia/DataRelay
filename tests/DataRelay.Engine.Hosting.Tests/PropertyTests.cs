using Xunit;

namespace DataRelay.Engine.Hosting.Tests;

// Tests that draw thousands of cases keep every core busy for seconds. Run
// beside the tests that wait a few seconds for a protocol to start, they
// would make those waits time out; run alone, after the rest, they take
// nothing from anyone.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PropertyTests
{
    public const string Name = "Property tests";
}
