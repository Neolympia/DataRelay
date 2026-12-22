using DataRelay.Contracts;

namespace DataRelay.Testing;

// The section of a station whose database is the test provider's; it has no
// field, so any field written in it is refused.
public sealed record TestDatabaseSection
{
    // A "database" part on the test provider, naming the credential given.
    public static DatabaseConfig Part(string? credential) =>
        new(credential) { Sections = new() { [TestCatalog.Section] = StationConfigJson.Section(new TestDatabaseSection()) } };
}
