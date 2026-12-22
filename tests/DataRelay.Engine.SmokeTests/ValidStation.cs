using DataRelay.Contracts;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Hosting;
using Xunit;

namespace DataRelay.Engine.SmokeTests;

// The engine only runs a validated station; a test's own station that fails
// validation is a broken test, reported with the errors.
internal static class ValidStation
{
    public static Station From(StationConfig config)
    {
        StationParseResult result = StationParser.Parse(config, EngineSetup.Catalog);
        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        return result.Station;
    }
}
