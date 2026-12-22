using DataRelay.Engine.Dispatch;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using DataRelay.Engine.Validation;
using Xunit;

namespace DataRelay.Engine.Tests.Dispatch;

// The connection a station's database runs with, from its credential.
public sealed class DatabaseCredentialTests
{
    private static readonly TestDatabaseProvider Other = new("other");

    private static readonly PieceCatalog Catalog = new([], [], [], [TestCatalog.Provider, Other]);

    private static readonly DatabaseLink Database = new(TestCatalog.Provider, new TestDatabaseConnection(), "PlantDb");

    // A credential set for the station's provider gives its connection; one
    // set for another provider gives none, and one not kept says it is not
    // set, both at the field naming the credential. A connection string
    // handed to another kind of database's driver would fail at every run,
    // or reach a server nobody meant.
    [Theory]
    [InlineData(TestDatabaseProvider.TestName, null)]
    [InlineData("other", SecretCodes.SecretOtherProvider)]
    [InlineData(null, SecretCodes.SecretNotSet)]
    public void ACredential_ServesOnlyTheProviderItWasSetFor(string? provider, string? code)
    {
        bool served = DatabaseCredential.TryConnectionOf(Database, new OneCredential(provider), Catalog, out Secret? connection, out ConfigurationError? problem);

        Assert.Equal(code is null, served);
        Assert.Equal(code is null ? "Server=sql01" : null, connection?.Reveal());
        Assert.Equal(code, problem?.Code);
        Assert.Equal(code is null ? null : DatabaseLink.CredentialPath, problem?.Path);
    }

    // A credential set for another provider is refused naming both providers
    // as a person reads them: by their titles in the message, by their labels
    // among the values the page translates; a provider no longer compiled in
    // is named as the credential keeps it, since nothing else names it.
    // Risk: a person told to set again a credential for "sqlServer", or for a
    // provider the page cannot name.
    [Theory]
    [InlineData("other", "Other database", "Other database")]
    [InlineData("gone", "gone", "gone")]
    public void ACredentialOfAnotherProvider_IsRefusedNamingBothAsAPersonReadsThem(string kept, string keptTitle, string keptLabel)
    {
        Assert.False(DatabaseCredential.TryConnectionOf(Database, new OneCredential(kept), Catalog, out _, out ConfigurationError? problem));

        string title = TestCatalog.Provider.Title;
        Assert.Equal(
            $"Secret 'PlantDb' was set for {keptTitle}, and this station's database is on {title}; set it again for {title}, or use another credential.",
            problem.Message);
        Assert.Equal((keptLabel, TestCatalog.Provider.Label), (problem.Values!["kept"], problem.Values["provider"]));
    }

    // A credential set nowhere is refused with both ways to set it, the page
    // and the command with its name, and with no environment variable. Naming
    // a variable would send whoever installs the station to set one that is
    // never read.
    [Fact]
    public void AMissingCredential_IsRefusedWithWhereToSetIt()
    {
        Assert.False(DatabaseCredential.TryConnectionOf(Database, new OneCredential(null), Catalog, out _, out ConfigurationError? problem));

        Assert.Equal(SecretCodes.SecretNotSet, problem.Code);
        Assert.Contains("Databases", problem.Message, StringComparison.Ordinal);
        Assert.Contains("DataRelay credentials set PlantDb", problem.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("DATARELAY_", problem.Message, StringComparison.Ordinal);
    }

    // A credential kept but unreadable is refused as such, at the field
    // naming it. Told as never set, it would send whoever reads it to set a
    // credential that is there, under a key to restore.
    [Fact]
    public void AnUnreadableCredential_IsRefusedAsSuch()
    {
        Assert.False(DatabaseCredential.TryConnectionOf(Database, new OneCredential(null, SealedState.Unreadable), Catalog, out _, out ConfigurationError? problem));

        Assert.Equal((SecretCodes.SecretUnreadable, DatabaseLink.CredentialPath), (problem.Code, problem.Path));
    }

    private sealed class OneCredential(string? provider, SealedState missing = SealedState.Absent) : ISecretResolver
    {
        public Credential? Resolve(string name) => provider is null ? null : new Credential(provider, new Secret("Server=sql01"));

        public SealedState StateOf(string name) => provider is null ? missing : SealedState.Sealed;
    }
}
