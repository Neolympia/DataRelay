using Xunit;

namespace DataRelay.Engine.SmokeTests;

// The test classes whose stations watch the trigger of the bench's "Echo"
// data block run one at a time: a station of one would serve the requests
// another raises, and each would count runs it did not ask for.
[CollectionDefinition(Name)]
public sealed class EchoBlockTurns
{
    public const string Name = "The Echo data block";
}
