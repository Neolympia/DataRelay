using System.Reflection;
using System.Text.Json;
using DataRelay.Contracts;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Validation;
using Xunit;

namespace DataRelay.Databases.SqlServer.Tests;

// The "sqlServer" section, as the provider reads it.
public sealed class SqlServerProviderTests
{
    private static readonly SqlServerProvider Provider = new();

    // The section has no field, as the provider offers none on the page: the
    // server, the database and the login are all in the credential. Risk: a
    // field added to the section that the page shows by its name in the
    // file, since no label is offered for it.
    [Fact]
    public void TheSection_HasNoField()
    {
        Assert.Empty(typeof(SqlServerLinkConfig).GetProperties(BindingFlags.Public | BindingFlags.Instance));
    }

    // The test pieces, with this provider in place of the test one.
    private static readonly PieceCatalog Catalog = new(
        [TestController.Instance], [TestCatalog.Protocol], [new TestBridge(TestCatalog.Section, TestCatalog.Name)], [Provider]);

    // Each invalid section the provider gives is refused at the section,
    // even beside a valid credential. Risk: an invalid section accepted, a
    // misspelt field ignored, or a refusal the page cannot place.
    [Fact]
    public void EveryInvalidSection_IsRefusedAtTheSection()
    {
        foreach (string written in SqlServerInvalidSections.All)
        {
            List<ConfigurationError> errors = [];

            Assert.Null(DatabaseLinkParser.Parse(Part(written), Catalog, errors));

            ConfigurationError refusal = Assert.Single(errors);
            Assert.Equal("Database.SqlServer", refusal.Path);
        }
    }

    // A new station's section reads back as a connection with nothing else to
    // fill in: what is left to choose is the credential, outside it. Risk: a
    // new station whose section the provider itself refuses.
    [Fact]
    public void ANewSection_ReadsBackAsAConnection()
    {
        List<ConfigurationError> errors = [];

        Assert.Equal(new SqlServerConnection(), Provider.Parse(Provider.NewSection(), "Database.SqlServer", errors));
        Assert.Empty(errors);
    }

    private static DatabaseConfig Part(string json) =>
        new("Db") { Sections = new() { [SqlServerLinkConfig.Section] = JsonElement.Parse(json) } };
}
