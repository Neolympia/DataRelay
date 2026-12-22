using DataRelay.Databases.SqlServer;
using DataRelay.Databases.SqlServer.Tests;
using DataRelay.Protocols.OpcUa;
using DataRelay.Protocols.OpcUa.Tests;

namespace DataRelay.WebStudio.Tests.Stations;

// The invalid sections each piece gives beside its own tests, by the name of
// its section, for the tests that walk the catalog. A piece added to the
// catalog without its examples is named by the test that asks for them.
internal static class InvalidSections
{
    private static readonly Dictionary<string, IReadOnlyList<string>> BySection = new(StringComparer.Ordinal)
    {
        [OpcUaLinkConfig.Section] = OpcUaInvalidSections.All,
        [SqlServerLinkConfig.Section] = SqlServerInvalidSections.All
    };

    public static IReadOnlyList<string> Of(string section) =>
        BySection.TryGetValue(section, out IReadOnlyList<string>? sections)
            ? sections
            : throw new KeyNotFoundException($"The piece of section '{section}' gives no invalid sections.");
}
