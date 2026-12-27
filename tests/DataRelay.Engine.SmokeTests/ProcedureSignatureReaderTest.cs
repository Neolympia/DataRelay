using DataRelay.Databases.SqlServer;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using Microsoft.Data.SqlClient;
using Xunit;

namespace DataRelay.Engine.SmokeTests;

// The signature as a real SQL Server's catalog gives it: types spelled back
// the way the station file writes them, what the engine cannot use named
// rather than dropped, and the three answers kept apart - a signature, no
// procedure the login can see, no database to ask.
public sealed class ProcedureSignatureReaderTest(SqlServerFixture sql) : IClassFixture<SqlServerFixture>
{
    private static readonly ProcedureSignatureReader Reader = new();

    // Every parameter comes back in declaration order with its type in the
    // file's spelling: lengths of nvarchar in characters, not the catalog's
    // bytes; "max" for a length of -1; decimal and numeric with precision and
    // scale; sysname as nvarchar(128); a fraction other than seven digits
    // kept. A type spelled wrongly would make every check against a correct
    // file report a difference, or let a wrong one through.
    [Fact]
    public async Task Read_SpellsEveryTypeAsTheFileWritesIt()
    {
        IReadOnlyList<ProcedureParameter> parameters = await Signature(SqlServerFixture.SignatureProcedureName);

        Assert.Equal(
            [
                ("Name", "nvarchar(64)"), ("Notes", "nvarchar(max)"), ("Code", "varchar(10)"), ("Blob", "varbinary(max)"),
                ("Price", "decimal(10,2)"), ("Weight", "numeric(18,0)"), ("Login", "nvarchar(128)"), ("At", "datetime2(3)"),
                ("Recipe", "dbo.RecipeCode"), ("Batch", "uniqueidentifier"), ("Total", "int")
            ],
            parameters.Select(parameter => (parameter.Name, parameter.TypeName)));
    }

    // Each spelling the engine can use reads back into the type the file's
    // own spelling parses to, so the comparison sees no difference where
    // there is none.
    [Fact]
    public async Task Read_SupportedTypes_ParseAsTheFilesSpellingDoes()
    {
        IReadOnlyList<ProcedureParameter> parameters = await Signature(SqlServerFixture.SignatureProcedureName);

        Assert.Equal(Parse("nvarchar(64)"), parameters[0].Type);
        Assert.Equal(Parse("nvarchar(max)"), parameters[1].Type);
        Assert.Equal(Parse("decimal(10,2)"), parameters[4].Type);
        Assert.Equal(Parse("decimal"), parameters[5].Type);
    }

    // A type the engine cannot send - a user-defined alias, a
    // uniqueidentifier - has no SqlType but keeps its name, so the person
    // reads which parameter cannot be used and why, instead of seeing it
    // vanish from the signature.
    [Fact]
    public async Task Read_UnsupportedTypes_AreNamedNotDropped()
    {
        IReadOnlyList<ProcedureParameter> parameters = await Signature(SqlServerFixture.SignatureProcedureName);

        Assert.Null(parameters.Single(parameter => parameter.Name == "Recipe").Type);
        Assert.Null(parameters.Single(parameter => parameter.Name == "Batch").Type);
    }

    // Only the parameters declared OUTPUT are outputs, and the return value
    // is not a parameter at all; an input taken for an output would make the
    // check refuse a correct block.
    [Fact]
    public async Task Read_MarksOnlyOutputParametersAsOutputs_AndLeavesTheReturnValueOut()
    {
        IReadOnlyList<ProcedureParameter> parameters = await Signature(SqlServerFixture.EchoProcedureName);

        Assert.Equal(
            [("Input", false), ("Label", false), ("Doubled", true), ("LabelUpper", true)],
            parameters.Select(parameter => (parameter.Name, parameter.IsOutput)));
    }

    // A name without a schema resolves as calling the procedure does,
    // against the login's default schema: dbo's procedure is found by its
    // bare name, one in another schema only with it. A lookup that searched
    // every schema would vouch for a block that fails when it runs.
    [Fact]
    public async Task Read_NameWithoutSchema_ResolvesAgainstTheDefaultSchema()
    {
        Secret connection = Connection();

        Assert.IsType<SignatureFound>(await Reader.ReadAsync(connection, "DataRelay_Echo", TestContext.Current.CancellationToken));
        Assert.IsType<SignatureNotFound>(await Reader.ReadAsync(connection, "DataRelay_Signature", TestContext.Current.CancellationToken));
    }

    // A procedure that does not exist, and an object by that name that is
    // not a procedure, are not found; neither is an empty signature, which
    // would let a block calling nothing look correct.
    [Fact]
    public async Task Read_NoSuchProcedure_IsNotFound()
    {
        Secret connection = Connection();

        Assert.IsType<SignatureNotFound>(await Reader.ReadAsync(connection, "dbo.DataRelay_Missing", TestContext.Current.CancellationToken));
        Assert.IsType<SignatureNotFound>(await Reader.ReadAsync(connection, SqlServerFixture.TableName, TestContext.Current.CancellationToken));
    }

    // A login without rights on a procedure cannot see it, and is told no
    // procedure was found rather than anything about the procedure; the same
    // login sees the procedure it may run, so the empty answer comes from
    // the rights and not from the impersonation. The connection stays out of
    // the pool: SQL Server drops a pooled connection that changed identity,
    // and the next test to take it would see a database that does not answer.
    [Fact]
    public async Task Read_ProcedureTheLoginMayNotRun_IsNotFound()
    {
        sql.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var connection = new SqlConnection(new SqlConnectionStringBuilder(sql.ConnectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync(ct);
#pragma warning disable CA2100 // The fixture's own constant user name
        await using (var impersonate = new SqlCommand($"EXECUTE AS USER = '{SqlServerFixture.LimitedUserName}'", connection))
#pragma warning restore CA2100
        {
            await impersonate.ExecuteNonQueryAsync(ct);
        }

        Assert.IsType<SignatureNotFound>(await ProcedureSignatureReader.ReadAsync(connection, SqlServerFixture.MixedProcedureName, ct));
        Assert.IsType<SignatureFound>(await ProcedureSignatureReader.ReadAsync(connection, SqlServerFixture.EchoProcedureName, ct));
    }

    // A server that cannot be reached is said to be so, never answered as a
    // procedure not found or a signature without parameters: a database
    // that is down is not a different signature. Out of the pool, since the
    // executor's test tries the same server at the same time, and a second
    // caller waiting on one pool times out waiting for it instead.
    [Fact]
    public async Task Read_UnreachableServer_IsReportedAsSuch()
    {
        var connection = new Secret("Server=127.0.0.1,1;Database=x;User Id=sa;Password=x;Connect Timeout=2;Pooling=false;TrustServerCertificate=true");

        SignatureLookup lookup = await Reader.ReadAsync(connection, SqlServerFixture.EchoProcedureName, TestContext.Current.CancellationToken);

        Assert.IsType<SignatureUnreachable>(lookup);
    }

    // The reader keeps connections of its own: while the stations hold every
    // one of theirs on a database it still reads a signature there, so
    // checking a station neither waits for the runs nor takes a connection
    // from them. With none of its own to spare within the wait, the database is
    // out of reach, like a server that does not answer, and never an exception
    // out of the reader: SqlClient says so with an InvalidOperationException
    // rather than a SqlException. Tried with the stations' pool of one, held by
    // the test, then with the reader's held whole, both apart from other tests'
    // through an application name none uses. The wait is the connection
    // string's own, long enough for the held connections to open on a machine
    // busy with other tests.
    [Fact]
    public async Task Read_NeedsAConnectionOfItsOwn_AndWithNoneToSpareIsUnreachable()
    {
        sql.SkipWhenAbsent();
        string connection = new SqlConnectionStringBuilder(sql.ConnectionString)
        {
            MaxPoolSize = 1,
            ConnectTimeout = 5,
            ApplicationName = "DataRelay signature pool test"
        }.ConnectionString;
        await using var station = new SqlConnection(connection);
        await station.OpenAsync(TestContext.Current.CancellationToken);

        SignatureLookup besideTheStation = await Reader.ReadAsync(new Secret(connection), SqlServerFixture.EchoProcedureName, TestContext.Current.CancellationToken);

        SqlConnectionStringBuilder own = ProcedureSignatureReader.Apart(new Secret(connection));
        SqlConnection[] held = [.. Enumerable.Range(0, own.MaxPoolSize).Select(_ => new SqlConnection(own.ConnectionString))];
        try
        {
            foreach (SqlConnection each in held)
            {
                await each.OpenAsync(TestContext.Current.CancellationToken);
            }

            SignatureLookup withNoneToSpare = await Reader.ReadAsync(new Secret(connection), SqlServerFixture.EchoProcedureName, TestContext.Current.CancellationToken);

            Assert.IsType<SignatureFound>(besideTheStation);
            Assert.IsType<SignatureUnreachable>(withNoneToSpare);
        }
        finally
        {
            foreach (SqlConnection each in held)
            {
                await each.DisposeAsync();
            }
        }
    }

    // A server that answers and turns the login away is said to have refused
    // it, not to be out of reach: a wrong user or password, and a database
    // the login cannot open, are credentials to correct, not a network to
    // wait for. Tried with a login that does not exist and with a database
    // that does not exist; SqlClient's message comes through.
    [Fact]
    public async Task Read_RefusedLogin_IsReportedAsSuch()
    {
        sql.SkipWhenAbsent();
        string noLogin = new SqlConnectionStringBuilder(sql.ConnectionString)
        {
            IntegratedSecurity = false,
            UserID = "DataRelayNoSuchLogin",
            Password = "not-a-password",
            Pooling = false
        }.ConnectionString;
        string noDatabase = new SqlConnectionStringBuilder(sql.ConnectionString)
        {
            InitialCatalog = $"DataRelayMissing_{Guid.NewGuid():N}",
            Pooling = false
        }.ConnectionString;

        SignatureLookup wrongLogin = await Reader.ReadAsync(new Secret(noLogin), SqlServerFixture.EchoProcedureName, TestContext.Current.CancellationToken);
        SignatureLookup wrongDatabase = await Reader.ReadAsync(new Secret(noDatabase), SqlServerFixture.EchoProcedureName, TestContext.Current.CancellationToken);

        Assert.Contains("DataRelayNoSuchLogin", Assert.IsType<SignatureLoginRefused>(wrongLogin).Detail, StringComparison.Ordinal);
        Assert.True(wrongDatabase is SignatureLoginRefused, $"A missing database came out as {wrongDatabase}.");
    }

    // A wait cut short by the caller is a cancellation, not the database's
    // answer, so the caller's own time limit decides what to do with it.
    // The address never answers, so the wait is still running when it is
    // cut; out of the pool and short, since SqlClient may keep trying after
    // the cancellation and hold what other tests need meanwhile.
    [Fact]
    public async Task Read_Cancelled_IsACancellation()
    {
        var connection = new Secret("Server=10.255.255.1;Database=x;User Id=sa;Password=x;Connect Timeout=3;Pooling=false;TrustServerCertificate=true");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromMilliseconds(300));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Reader.ReadAsync(connection, SqlServerFixture.EchoProcedureName, cts.Token));
    }

    private Secret Connection()
    {
        sql.SkipWhenAbsent();
        return new Secret(sql.ConnectionString);
    }

    private async Task<IReadOnlyList<ProcedureParameter>> Signature(string procedure)
    {
        SignatureLookup lookup = await Reader.ReadAsync(Connection(), procedure, TestContext.Current.CancellationToken);
        return Assert.IsType<SignatureFound>(lookup).Parameters;
    }

    private static SqlType Parse(string text) => SqlType.TryParse(text, out SqlType? type) ? type : throw new ArgumentException(text);
}
