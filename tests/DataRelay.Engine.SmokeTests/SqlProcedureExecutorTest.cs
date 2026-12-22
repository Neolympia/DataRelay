using DataRelay.Controllers.Siemens;
using DataRelay.Databases.SqlServer;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Programs;
using DataRelay.Engine.Secrets;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DataRelay.Engine.SmokeTests;

// The engine's own executor against a real SQL Server: parameters declared the
// way the block's signature says, the values that come back, the failure paths
// the runner relies on, and the one SqlClient quirk that would otherwise turn a
// timeout into a database error. Turning what comes back into PLC values is
// PlcConvert's job and has its own tests; the two cases where that refusal
// starts from a real server's answer are kept here.
public sealed class SqlProcedureExecutorTest(SqlServerFixture sql) : IClassFixture<SqlServerFixture>
{
    // Every parameter is sent to the server with the SQL type the block's
    // signature declares, and each output comes back as the matching CLR
    // value. A parameter declared with a wrong type would be converted
    // silently by the server and change the value the procedure sees.
    [Fact]
    public async Task Call_DeclaresEveryParameterAsTheSignatureSays_AndReturnsTheOutputs()
    {
        ProcedureCall execution = Execute(
            SqlServerFixture.MixedProcedureName,
            [Input("Flag", "bit"), Input("Small", "smallint"), Input("Unsigned", "bigint"), Input("Text", "nvarchar(32)"), Input("Ratio", "real")],
            [Output("OutSmall", "smallint"), Output("OutUnsigned", "bigint"), Output("OutText", "nvarchar(32)"), Output("OutFlag", "bit")]);

        IReadOnlyList<object?> outputs = await Executor().CallAsync(Given(execution, [true, (short)41, 4_000_000_000L, "station-a", 0.5f]),
            TestContext.Current.CancellationToken);

        Assert.Equal((short)42, Assert.IsType<short>(outputs[0]));
        Assert.Equal(4_000_000_000L, Assert.IsType<long>(outputs[1]));
        Assert.Equal("STATION-A", Assert.IsType<string>(outputs[2]));
        Assert.True(Assert.IsType<bool>(outputs[3]));
    }

    // A procedure that raises an error is reported as ProcedureFailed
    // carrying the server's own message, so the person reading the PLC panel
    // sees why the database refused.
    [Fact]
    public async Task Call_ProcedureThatThrows_ReportsItsOwnMessage()
    {
        ProcedureCall execution = Execute(SqlServerFixture.FailingProcedureName, [Input("RecipeId", "int")], []);

        TransactionException ex = await Assert.ThrowsAsync<TransactionException>(
            () => Executor().CallAsync(Given(execution, [7]), TestContext.Current.CancellationToken));

        Assert.Equal(ErrorCode.ProcedureFailed, ex.Error.Code);
        Assert.Contains("Recipe does not exist", ex.Error.Detail, StringComparison.Ordinal);
    }

    // A cancelled call is a cancellation, not the database saying no: the
    // block's timeout did its job, and the PLC must hear ExecuteTimeout
    // rather than ProcedureFailed.
    [Fact]
    public async Task Call_Cancelled_SurfacesAsCancellationNotAsDatabaseError()
    {
        ProcedureCall execution = Execute(SqlServerFixture.SlowProcedureName, [], []);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromMilliseconds(300));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Executor().CallAsync(execution, cts.Token));
    }

    // Whenever the cancellation lands, it comes out as a cancellation, so an
    // execute block that runs out of time reports its timeout rather than an
    // unexpected failure. About once in a hundred, a cancellation caught at
    // one moment of the call makes SqlClient throw an InvalidOperationException
    // of its own instead; two hundred cancellations at 1 to 40 ms on a warm
    // connection meet that moment more or less every run.
    [Fact]
    public async Task Call_CancelledAtAnyMoment_IsACancellation()
    {
        ProcedureCall execution = Execute(SqlServerFixture.SlowProcedureName, [], []);
        SqlProcedureExecutor executor = Executor();

        for (int attempt = 0; attempt < 200; attempt++)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            cts.CancelAfter(TimeSpan.FromMilliseconds(1 + (attempt % 40)));

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => executor.CallAsync(execution, cts.Token));
        }
    }

    // A value the procedure returns that does not fit the PLC tag's type is
    // refused as not convertible, never wrapped or truncated into a wrong
    // number. Writing a wrong number to a machine is worse than failing the
    // run.
    [Fact]
    public async Task Call_OutputTooLargeForThePlcTag_IsRefusedBeforeReachingIt()
    {
        ProcedureCall execution = Execute(SqlServerFixture.OverflowingProcedureName, [], [Output("Out", "bigint")]);

        IReadOnlyList<object?> outputs = await Executor().CallAsync(execution, TestContext.Current.CancellationToken);

        TransactionException ex = Assert.Throws<TransactionException>(() => PlcConvert.ToPlc(outputs[0], SiemensTypes.UDInt, null, "@Out"));
        Assert.Equal(ErrorCode.ValueNotConvertible, ex.Error.Code);
    }

    // A decimal output comes back as a System.Decimal with every digit it
    // holds: a decimal(20,0) as large as a ULInt exactly, and one of 38
    // fractional digits rounded to the 28 System.Decimal keeps. Risk:
    // SqlClient's Value overflowing on a decimal wider than System.Decimal,
    // and the run ending as an unexpected failure.
    [Fact]
    public async Task Call_DecimalOutputs_ComeBackWithTheirDigits()
    {
        ProcedureCall execution = Execute(SqlServerFixture.DecimalsProcedureName, [], [Output("Whole", "decimal(20,0)"), Output("Fine", "decimal(38,38)")]);

        IReadOnlyList<object?> outputs = await Executor().CallAsync(execution, TestContext.Current.CancellationToken);

        Assert.Equal(18_446_744_073_709_551_615m, Assert.IsType<decimal>(outputs[0]));
        Assert.Equal(0.1234567890123456789012345679m, Assert.IsType<decimal>(outputs[1]));
    }

    // A decimal output whose whole part is past what a System.Decimal holds
    // stops the call as not convertible, naming the parameter. Risk: the
    // overflow inside SqlClient reaching the PLC as an unexpected failure.
    [Fact]
    public async Task Call_DecimalOutputPastSystemDecimal_IsNotConvertible()
    {
        ProcedureCall execution = Execute(SqlServerFixture.HugeDecimalProcedureName, [], [Output("Out", "decimal(38,0)")]);

        TransactionException ex = await Assert.ThrowsAsync<TransactionException>(() =>
            Executor().CallAsync(execution, TestContext.Current.CancellationToken));

        Assert.Equal(ErrorCode.ValueNotConvertible, ex.Error.Code);
        Assert.Contains("@Out", ex.Error.Detail, StringComparison.Ordinal);
    }

    // A procedure may hand back NULL for an output, and it stops there: no
    // PLC tag holds a null, so the value is refused before anything is
    // written.
    [Fact]
    public async Task Call_NullOutput_IsRefusedBeforeReachingThePlc()
    {
        ProcedureCall execution = Execute(SqlServerFixture.NullingProcedureName, [], [Output("Out", "int")]);

        IReadOnlyList<object?> outputs = await Executor().CallAsync(execution, TestContext.Current.CancellationToken);

        Assert.Null(outputs[0]);
        TransactionException ex = Assert.Throws<TransactionException>(() => PlcConvert.ToPlc(outputs[0], SiemensTypes.DInt, null, "@Out"));
        Assert.Contains("null", ex.Error.Detail, StringComparison.Ordinal);
    }

    // A server that cannot be reached is reported as DatabaseUnreachable,
    // distinct from a procedure that failed, so the PLC program can tell a
    // database that is down from a request that was refused.
    [Fact]
    public async Task Call_UnreachableServer_IsReportedAsSuch()
    {
        var executor = new SqlProcedureExecutor(
            new Secret("Server=127.0.0.1,1;Database=x;User Id=sa;Password=x;Connect Timeout=2;TrustServerCertificate=true"),
            NullLogger<SqlProcedureExecutor>.Instance);

        TransactionException ex = await Assert.ThrowsAsync<TransactionException>(
            () => executor.CallAsync(Execute(SqlServerFixture.EchoProcedureName, [], []), TestContext.Current.CancellationToken));

        Assert.Equal(ErrorCode.DatabaseUnreachable, ex.Error.Code);
    }

    // A pool with no connection to spare within the wait is reported as
    // DatabaseUnreachable, as a server that does not answer, and never as an
    // unexpected failure: SqlClient says so with an InvalidOperationException
    // rather than a SqlException. Tried with a pool of one connection, held by
    // the test; a pool of its own, through an application name no other test
    // uses. The connection string, and with it its ConnectTimeout, is shared by
    // the held connection and the wait, so the wait is long enough for that
    // connection to open on a machine busy with other tests. Risk: a PLC told
    // UnexpectedFailure while many slow calls fill the pool.
    [Fact]
    public async Task Call_PoolWithNoConnectionToSpare_IsReportedAsUnreachable()
    {
        sql.SkipWhenAbsent();
        string connection = new SqlConnectionStringBuilder(sql.ConnectionString)
        {
            MaxPoolSize = 1,
            ConnectTimeout = 5,
            ApplicationName = "DataRelay executor pool test"
        }.ConnectionString;
        await using var held = new SqlConnection(connection);
        await held.OpenAsync(TestContext.Current.CancellationToken);
        var executor = new SqlProcedureExecutor(new Secret(connection), NullLogger<SqlProcedureExecutor>.Instance);

        TransactionException ex = await Assert.ThrowsAsync<TransactionException>(
            () => executor.CallAsync(Execute(SqlServerFixture.EchoProcedureName, [], []), TestContext.Current.CancellationToken));

        Assert.Equal(ErrorCode.DatabaseUnreachable, ex.Error.Code);
    }

    private SqlProcedureExecutor Executor()
    {
        sql.SkipWhenAbsent();
        return new SqlProcedureExecutor(new Secret(sql.ConnectionString), NullLogger<SqlProcedureExecutor>.Instance);
    }

    private static ProcedureCall Execute(string procedure, IReadOnlyList<CallInput> inputs, IReadOnlyList<CallOutput> outputs) => new(procedure, inputs, outputs);

    // The call with its inputs given these values, in order.
    private static ProcedureCall Given(ProcedureCall call, IReadOnlyList<object?> values) =>
        call with { Inputs = [.. call.Inputs.Select((input, i) => input with { Value = values[i] })] };

    private static CallInput Input(string parameter, string type) => new(parameter, Type(type), null);

    private static CallOutput Output(string parameter, string type) => new(parameter, Type(type));

    private static SqlType Type(string text) => SqlType.TryParse(text, out SqlType? type) ? type : throw new ArgumentException(text);
}
