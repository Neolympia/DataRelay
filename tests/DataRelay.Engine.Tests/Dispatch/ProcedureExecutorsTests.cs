using DataRelay.Engine.Dispatch;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using DataRelay.Engine.Tests.Runtime;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DataRelay.Engine.Tests.Dispatch;

// Each station's executor, made by the provider its database names, with the
// connection its credential holds.
public sealed class ProcedureExecutorsTests
{
    // A station's executor is made by the provider its database link holds,
    // and by no other: procedures sent to the wrong kind of database would
    // fail at every run.
    [Fact]
    public void AnExecutor_IsMadeByTheProviderTheStationHolds()
    {
        var test = new CountingExecutors();
        var other = new CountingExecutors();
        var otherProvider = new TestDatabaseProvider("other", other);
        var executors = ExecutorsOf(new ChangingSecrets { Provider = "other" }, new TestDatabaseProvider(TestDatabaseProvider.TestName, test), otherProvider);

        Made(executors, new DatabaseLink(otherProvider, new TestDatabaseConnection(), "Db"));

        Assert.Equal((0, 1), (test.Made.Count, other.Made.Count));
    }

    // A station whose provider is not in the catalog is a registration
    // forgotten, said as such whatever its credential gives, never an
    // executor made by another provider in its place, even one of the same
    // name, nor a credential to set again.
    [Fact]
    public void AProviderNotInTheCatalog_IsSaid_NotReplaced()
    {
        var test = new CountingExecutors();
        var executors = ExecutorsOf(new ChangingSecrets { Value = null }, new TestDatabaseProvider(TestDatabaseProvider.TestName, test));

        var refused = Assert.Throws<InvalidOperationException>(() => executors.TryCreate(Link(new TestDatabaseProvider(TestDatabaseProvider.TestName, test)), out _, out _));
        Assert.Contains("is not in the catalog", refused.Message, StringComparison.Ordinal);
        Assert.Empty(test.Made);
    }

    // The provider is handed the connection the station's credential holds,
    // and nothing when the credential cannot serve, which is answered with
    // the credential's reason, never thrown as a bug: an executor made
    // without it would fail at every run, or reach a server nobody meant.
    [Fact]
    public void AnExecutor_IsMadeWithTheCredentialsConnection_OrNotAtAll()
    {
        var made = new CountingExecutors();
        var secrets = new ChangingSecrets();
        var provider = new TestDatabaseProvider(TestDatabaseProvider.TestName, made);
        var executors = ExecutorsOf(secrets, provider);

        Made(executors, Link(provider));
        secrets.Provider = "other";
        Assert.False(executors.TryCreate(Link(provider), out IProcedureExecutor? none, out string? problem));
        Assert.Null(none);
        Assert.False(string.IsNullOrEmpty(problem));

        Assert.Equal(["Server=one"], made.Made.Select(connection => connection.Reveal()));
    }

    // While the credential serves, whether an executor is current is its
    // provider's to say, from the value the credential gives now; a
    // credential that can no longer be read, or was set again for another
    // provider, leaves the executor current. A change missed would leave a
    // station on a database nobody checked; a credential that cannot serve
    // must not stop a running line on its next apply, which refuses the
    // station with the reason.
    [Fact]
    public void AnExecutor_StaysCurrentWhenItsCredentialCannotServe()
    {
        var made = new CountingExecutors();
        var secrets = new ChangingSecrets();
        var provider = new TestDatabaseProvider(TestDatabaseProvider.TestName, made);
        var executors = ExecutorsOf(secrets, provider);
        DatabaseLink database = Link(provider);
        IProcedureExecutor executor = Made(executors, database);

        Assert.True(executors.IsCurrent(executor, database));

        secrets.Value = "Server=two";
        Assert.False(executors.IsCurrent(executor, database));

        secrets.Provider = "other";
        Assert.True(executors.IsCurrent(executor, database));

        secrets.Value = null;
        Assert.True(executors.IsCurrent(executor, database));
    }

    private static IProcedureExecutor Made(ProcedureExecutors executors, DatabaseLink database)
    {
        Assert.True(executors.TryCreate(database, out IProcedureExecutor? executor, out string? problem), problem);
        return executor;
    }

    private static ProcedureExecutors ExecutorsOf(ISecretResolver secrets, params IDatabaseProvider[] providers) =>
        new(new PieceCatalog([], [], [], providers), secrets, NullLoggerFactory.Instance);

    private static DatabaseLink Link(IDatabaseProvider provider) => new(provider, new TestDatabaseConnection(), "Db");

    // Its executors current while the connection is the one each was made
    // with.
    private sealed class CountingExecutors : IProcedureExecutorFactory
    {
        private readonly Dictionary<IProcedureExecutor, Secret> _made = [];

        public IReadOnlyList<Secret> Made => [.. _made.Values];

        public IProcedureExecutor Create(Secret connection)
        {
            var executor = new FakeProcedureExecutor();
            _made.Add(executor, connection);
            return executor;
        }

        public bool IsCurrent(IProcedureExecutor executor, Secret connection) =>
            _made[executor].Reveal() == connection.Reveal();
    }

    private sealed class ChangingSecrets : ISecretResolver
    {
        public string? Value { get; set; } = "Server=one";

        public string Provider { get; set; } = TestDatabaseProvider.TestName;

        public Credential? Resolve(string name) => Value is null ? null : new Credential(Provider, new Secret(Value));

        public SealedState StateOf(string name) => Value is null ? SealedState.Absent : SealedState.Sealed;
    }
}
