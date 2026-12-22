using Xunit;

namespace DataRelay.Engine.Tests;

// Tests that draw thousands of cases keep every core busy for seconds. Run
// beside the runtime's tests, which wait a few seconds for a connection or an
// answer, they made those waits time out; run alone, after the rest, they
// take nothing from anyone.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PropertyTests
{
    public const string Name = "Property tests";
}
