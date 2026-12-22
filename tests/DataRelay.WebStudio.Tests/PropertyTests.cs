using Xunit;

namespace DataRelay.WebStudio.Tests;

// Tests that draw hundreds of cases keep every core busy for seconds. Run
// beside the studio's tests, which wait for a host, a channel or a timer,
// they could make those waits time out; run alone, after the rest, they take
// nothing from anyone.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PropertyTests
{
    public const string Name = "Property tests";
}
