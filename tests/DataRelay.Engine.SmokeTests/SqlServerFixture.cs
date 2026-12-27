using Microsoft.Data.SqlClient;
using Xunit;

namespace DataRelay.Engine.SmokeTests;

// A SQL Server named by a connection string in an environment variable, with a
// database of its own for the lifetime of a test class, seeded with the stored
// procedures the tests call. Without the variable the tests that need it are
// skipped, since no server is there to test against; with it, a server that
// does not answer fails them, so a broken server is never mistaken for a
// missing one. The database's name is new on every run and the database is
// dropped with the fixture, so nothing about a run survives it and two runs
// on one server never meet.
public sealed class SqlServerFixture : IAsyncLifetime
{
    public const string ConnectionVariable = "DATARELAY_TEST_SQL_CONNECTION";

    public const string EchoProcedureName = "dbo.DataRelay_Echo";

    private readonly string? _serverConnection = Environment.GetEnvironmentVariable(ConnectionVariable) is { Length: > 0 } text ? SqlTestDatabase.Patient(text) : null;

    private readonly string _database = $"DataRelaySmoke_{Guid.NewGuid():N}";

    private bool _created;

    public string ConnectionString => new SqlConnectionStringBuilder(
        _serverConnection ?? throw new InvalidOperationException($"{ConnectionVariable} is not set."))
    {
        InitialCatalog = _database
    }.ConnectionString;

    // Called by every test that talks to the database, before it does.
    public void SkipWhenAbsent() =>
        Assert.SkipWhen(_serverConnection is null, $"No SQL Server to test against: {ConnectionVariable} is not set.");

    public async ValueTask InitializeAsync()
    {
        if (_serverConnection is null)
        {
            return;
        }

        // The name is made here from a GUID, never from outside text.
        await SqlTestDatabase.CreateAsync(_serverConnection, _database);
        _created = true;

        // Deliberately trivial: echoes its inputs back through output
        // parameters and a return value, which is enough to prove every
        // direction of the SqlClient parameter plumbing works.
        const string createProcedure = $"""
            CREATE PROCEDURE {EchoProcedureName}
                @Input      INT,
                @Label      NVARCHAR(64),
                @Doubled    INT OUTPUT,
                @LabelUpper NVARCHAR(64) OUTPUT
            AS
            BEGIN
                SET NOCOUNT ON;
                SET @Doubled = @Input * 2;
                SET @LabelUpper = UPPER(@Label);
                RETURN 0;
            END
            """;

        // Procedures the engine's own executor is exercised against: one per
        // behaviour the runner has to cope with.
        const string createMixed = $"""
            CREATE PROCEDURE {MixedProcedureName}
                @Flag        BIT,
                @Small       SMALLINT,
                @Unsigned    BIGINT,
                @Text        NVARCHAR(32),
                @Ratio       REAL,
                @OutSmall    SMALLINT     OUTPUT,
                @OutUnsigned BIGINT       OUTPUT,
                @OutText     NVARCHAR(32) OUTPUT,
                @OutFlag     BIT          OUTPUT
            AS
            BEGIN
                SET NOCOUNT ON;
                SET @OutSmall = @Small + 1;
                SET @OutUnsigned = @Unsigned;
                SET @OutText = UPPER(@Text);
                SET @OutFlag = @Flag;
            END
            """;

        const string createFailing = $"""
            CREATE PROCEDURE {FailingProcedureName} @RecipeId INT
            AS
            BEGIN
                THROW 50001, 'Recipe does not exist', 1;
            END
            """;

        const string createSlow = $"""
            CREATE PROCEDURE {SlowProcedureName}
            AS
            BEGIN
                WAITFOR DELAY '00:00:10';
            END
            """;

        const string createOverflowing = $"""
            CREATE PROCEDURE {OverflowingProcedureName} @Out BIGINT OUTPUT
            AS
            BEGIN
                SET @Out = 5000000000;
            END
            """;

        const string createDecimals = $"""
            CREATE PROCEDURE {DecimalsProcedureName}
                @Whole DECIMAL(20,0) OUTPUT,
                @Fine  DECIMAL(38,38) OUTPUT
            AS
            BEGIN
                SET @Whole = 18446744073709551615;
                SET @Fine = 0.12345678901234567890123456789012345678;
            END
            """;

        const string createHugeDecimal = $"""
            CREATE PROCEDURE {HugeDecimalProcedureName} @Out DECIMAL(38,0) OUTPUT
            AS
            BEGIN
                SET @Out = 1000000000000000000000000000000;
            END
            """;

        // The echo, three seconds late: a run that is still in its procedure
        // while a test breaks the link to the PLC.
        const string createEchoSlowly = $"""
            CREATE PROCEDURE {EchoSlowlyProcedureName}
                @Input      INT,
                @Label      NVARCHAR(64),
                @Doubled    INT OUTPUT,
                @LabelUpper NVARCHAR(64) OUTPUT
            AS
            BEGIN
                SET NOCOUNT ON;
                WAITFOR DELAY '00:00:03';
                SET @Doubled = @Input * 2;
                SET @LabelUpper = UPPER(@Label);
            END
            """;

        // A procedure that holds a database transaction open: one row in,
        // half a minute, then the commit. A session ended while it waits shows
        // whether the row stays.
        const string createLedger = $"CREATE TABLE {LedgerTableName} (Id INT)";
        const string createBooking = $"""
            CREATE PROCEDURE {BookingProcedureName} @Id INT
            AS
            BEGIN
                SET NOCOUNT ON;
                BEGIN TRANSACTION;
                INSERT {LedgerTableName} (Id) VALUES (@Id);
                WAITFOR DELAY '00:00:30';
                COMMIT;
            END
            """;

        // The booking, refused after its row is in: a THROW leaves the
        // transaction open, as nothing in the procedure rolls it back.
        const string createRefusedBooking = $"""
            CREATE PROCEDURE {RefusedBookingProcedureName} @Id INT
            AS
            BEGIN
                SET NOCOUNT ON;
                BEGIN TRANSACTION;
                INSERT {LedgerTableName} (Id) VALUES (@Id);
                THROW 50002, 'Booking refused', 1;
            END
            """;

        const string createNulling = $"""
            CREATE PROCEDURE {NullingProcedureName} @Out INT OUTPUT
            AS
            BEGIN
                SET @Out = NULL;
            END
            """;

        // A signature to read back: a type of every spelling the file has to
        // reproduce, types the engine cannot use, an output, and a schema
        // other than dbo. The schema and the alias type each need a batch of
        // their own before the procedure. The table is an object by name that
        // is not a procedure.
        const string createSchema = "CREATE SCHEMA line";
        const string createTable = $"CREATE TABLE {TableName} (Id INT)";
        const string createAliasType = "CREATE TYPE dbo.RecipeCode FROM NVARCHAR(10)";
        const string createSignature = $"""
            CREATE PROCEDURE {SignatureProcedureName}
                @Name   NVARCHAR(64),
                @Notes  NVARCHAR(MAX),
                @Code   VARCHAR(10),
                @Blob   VARBINARY(MAX),
                @Price  DECIMAL(10,2),
                @Weight NUMERIC,
                @Login  SYSNAME,
                @At     DATETIME2(3),
                @Recipe dbo.RecipeCode,
                @Batch  UNIQUEIDENTIFIER,
                @Total  INT OUTPUT
            AS
            BEGIN
                SET NOCOUNT ON;
                SET @Total = 0;
            END
            """;

        // A user with no login, allowed to run the echo procedure and nothing
        // else, which is what a production login with narrow rights sees.
        const string createLimitedUser = $"""
            CREATE USER {LimitedUserName} WITHOUT LOGIN;
            GRANT EXECUTE ON {EchoProcedureName} TO {LimitedUserName};
            """;

        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync();

        foreach (string script in new[] { createProcedure, createMixed, createFailing, createSlow, createOverflowing, createDecimals, createHugeDecimal, createNulling, createEchoSlowly, createLedger, createBooking, createRefusedBooking, createSchema, createTable, createAliasType, createSignature, createLimitedUser })
        {
#pragma warning disable CA2100 // The fixture's own constant scripts, never text that came from anyone
            await using var command = new SqlCommand(script, connection);
#pragma warning restore CA2100
            await command.ExecuteNonQueryAsync();
        }
    }

    public const string MixedProcedureName = "dbo.DataRelay_Mixed";
    public const string FailingProcedureName = "dbo.DataRelay_Fails";
    public const string SlowProcedureName = "dbo.DataRelay_Slow";
    public const string OverflowingProcedureName = "dbo.DataRelay_Overflows";
    public const string NullingProcedureName = "dbo.DataRelay_Nulls";
    public const string EchoSlowlyProcedureName = "dbo.DataRelay_EchoSlowly";
    public const string BookingProcedureName = "dbo.DataRelay_Books";
    public const string RefusedBookingProcedureName = "dbo.DataRelay_RefusesBooking";
    public const string LedgerTableName = "dbo.DataRelay_Ledger";
    public const string DecimalsProcedureName = "dbo.DataRelay_Decimals";
    public const string HugeDecimalProcedureName = "dbo.DataRelay_HugeDecimal";
    public const string SignatureProcedureName = "line.DataRelay_Signature";
    public const string LimitedUserName = "DataRelay_Limited";
    public const string TableName = "dbo.DataRelay_Recipes";

    public async ValueTask DisposeAsync()
    {
        if (!_created)
        {
            return;
        }

        // The pooled connections the tests leave open would keep the database
        // in use; single-user mode with rollback closes them before the drop.
        // The client's pools are left alone: clearing them reaches every test
        // class running in parallel, and empties a pool another test holds on
        // purpose.
        await ExecuteOnServerAsync($"""
            ALTER DATABASE [{_database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
            DROP DATABASE [{_database}];
            """);
    }

    private async Task ExecuteOnServerAsync(string script)
    {
        await using var connection = new SqlConnection(_serverConnection);
        await connection.OpenAsync();
#pragma warning disable CA2100 // The fixture's own scripts around a GUID it made, never text that came from anyone
        await using var command = new SqlCommand(script, connection);
#pragma warning restore CA2100
        // Under the load of the whole suite the server can answer past
        // SqlClient's 30 seconds. The fixture only prepares the ground, so
        // waiting longer hides nothing about the engine.
        command.CommandTimeout = 120;
        await command.ExecuteNonQueryAsync();
    }
}
