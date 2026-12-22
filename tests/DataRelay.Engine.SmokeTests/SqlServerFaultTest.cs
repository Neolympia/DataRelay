using DataRelay.Databases.SqlServer;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DataRelay.Engine.SmokeTests;

// The executor against a real SQL Server that ends its sessions as a restart
// ends them: in the middle of a call, and while they wait in the pool. A
// session is ended with KILL from another connection, which is what a
// restart does to each of them; each test's executor has a pool of its own,
// through an application name no other test uses, so the sessions killed are
// only its own.
public sealed class SqlServerFaultTest(SqlServerFixture sql) : IClassFixture<SqlServerFixture>
{
    // A session the server ends while the procedure holds a database
    // transaction open stops the call with an error the PLC hears, never an
    // unexpected failure, and the transaction is rolled back: the row it had
    // written is not there. The next call through the same executor goes
    // through. Risk: a PLC told the request was carried out, or a half-done
    // booking left in the database, after SQL Server restarts mid-run.
    [Fact]
    public async Task Call_SessionEndedMidTransaction_FailsAndLeavesNothing()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string application = Application();
        SqlProcedureExecutor executor = Executor(application);

        Task<IReadOnlyList<object?>> booking = executor.CallAsync(Booking(7), ct);
        await KillAsync(application, waiting: true, ct);

        TransactionException ex = await Assert.ThrowsAsync<TransactionException>(() => booking);
        Assert.Equal(ErrorCode.ProcedureFailed, ex.Error.Code);
        Assert.Equal(0, await LedgerCountAsync(7, ct));

        await executor.CallAsync(Echo(), ct);
    }

    // Once the server has ended the sessions an executor's pool holds, as a
    // restart does while the station waits for its next run, the next call
    // still goes through: a dead session in the pool is never handed to it.
    // Risk: the first run after every SQL Server restart failing on the PLC.
    [Fact]
    public async Task Call_AfterThePooledSessionsWereEnded_GoesThrough()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string application = Application();
        SqlProcedureExecutor executor = Executor(application);
        await executor.CallAsync(Echo(), ct);

        await KillAsync(application, waiting: false, ct);

        IReadOnlyList<object?> outputs = await executor.CallAsync(Echo(), ct);
        Assert.Equal(42, outputs[0]);
    }

    // A call DataRelay gives up on, as an EXECUTE block does when its timeout
    // runs out, leaves no database transaction open behind it: what the
    // procedure had written is rolled back as soon as the server ends the
    // session, within seconds, not when the pool hands the connection out
    // again, and no lock of it is held meanwhile. Risk: a table of the plant
    // locked by a session DataRelay keeps in its pool.
    [Fact]
    public async Task Call_GivenUpMidTransaction_LeavesNoTransactionOpen()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string application = Application();
        SqlProcedureExecutor executor = Executor(application);

        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(1));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => executor.CallAsync(Booking(9), timeout.Token));
        }

        Assert.Equal(0, await OpenTransactionsSettledAsync(application, ct));
        Assert.Equal(0, await LedgerCountAsync(9, ct));
    }

    // A procedure that fails inside a database transaction it left open is
    // reported as ProcedureFailed with its own message, and the transaction
    // is rolled back before the connection goes back to the pool: the row it
    // had written is gone and no lock of it is held. Risk: a refused request
    // whose half-written booking stays locked, then committed by whatever
    // the pooled connection runs next.
    [Fact]
    public async Task Call_FailingMidTransaction_LeavesNoTransactionOpen()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string application = Application();
        SqlProcedureExecutor executor = Executor(application);

        TransactionException ex = await Assert.ThrowsAsync<TransactionException>(
            () => executor.CallAsync(new(SqlServerFixture.RefusedBookingProcedureName, [new CallInput("Id", Type("int"), 11)], []), ct));

        Assert.Equal(ErrorCode.ProcedureFailed, ex.Error.Code);
        Assert.Contains("Booking refused", ex.Error.Detail, StringComparison.Ordinal);
        Assert.Equal(0, await OpenTransactionsAsync(application, ct));
        Assert.Equal(0, await LedgerCountAsync(11, ct));
    }

    private static string Application() => $"DataRelay fault test {Guid.NewGuid():N}";

    private SqlProcedureExecutor Executor(string application)
    {
        sql.SkipWhenAbsent();
        string connection = new SqlConnectionStringBuilder(sql.ConnectionString) { ApplicationName = application }.ConnectionString;
        return new SqlProcedureExecutor(new Secret(connection), NullLogger<SqlProcedureExecutor>.Instance);
    }

    // Ends every session of the application, once there is one; with
    // waiting, once one of them waits in the procedure's WAITFOR. KILL
    // answers once a session is marked, which closes a moment later; it is
    // waited for until gone, as a restart has ended every session before the
    // server answers again. Without the wait, a busy machine hands the next
    // call a pooled connection whose session is still closing.
    private async Task KillAsync(string application, bool waiting, CancellationToken ct)
    {
        await using var connection = new SqlConnection(sql.ConnectionString);
        await connection.OpenAsync(ct);
        List<short> ended = await EndAsync(connection, application, waiting, ct);
        await GoneAsync(connection, application, ended, ct);
    }

    private static async Task<List<short>> EndAsync(SqlConnection connection, string application, bool waiting, CancellationToken ct)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(10);
        while (true)
        {
            await using var find = new SqlCommand("""
                SELECT s.session_id
                FROM sys.dm_exec_sessions s
                LEFT JOIN sys.dm_exec_requests r ON r.session_id = s.session_id
                WHERE s.program_name = @Application AND (@Waiting = 0 OR r.wait_type = 'WAITFOR')
                """, connection);
            find.Parameters.AddWithValue("@Application", application);
            find.Parameters.AddWithValue("@Waiting", waiting);
            var sessions = new List<short>();
            await using (SqlDataReader reader = await find.ExecuteReaderAsync(ct))
            {
                while (await reader.ReadAsync(ct))
                {
                    sessions.Add(reader.GetInt16(0));
                }
            }

            if (sessions.Count > 0)
            {
                foreach (short session in sessions)
                {
                    // KILL takes no variable, so the server builds the statement.
                    await using var kill = new SqlCommand("DECLARE @Kill NVARCHAR(20) = N'KILL ' + CAST(@Session AS NVARCHAR(10)); EXEC (@Kill);", connection);
                    kill.Parameters.AddWithValue("@Session", session);
                    await kill.ExecuteNonQueryAsync(ct);
                }

                return sessions;
            }

            Assert.True(DateTime.UtcNow < deadline, $"No session of {application} to end.");
            await Task.Delay(50, ct);
        }
    }

    private static async Task GoneAsync(SqlConnection connection, string application, List<short> sessions, CancellationToken ct)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(10);
        while (true)
        {
            await using var left = new SqlCommand("""
                SELECT COUNT(*)
                FROM sys.dm_exec_sessions
                WHERE program_name = @Application AND session_id IN (SELECT CAST(value AS SMALLINT) FROM STRING_SPLIT(@Sessions, ','))
                """, connection);
            left.Parameters.AddWithValue("@Application", application);
            left.Parameters.AddWithValue("@Sessions", string.Join(',', sessions));
            if ((int)(await left.ExecuteScalarAsync(ct))! == 0)
            {
                return;
            }

            Assert.True(DateTime.UtcNow < deadline, $"The sessions of {application} did not end.");
            await Task.Delay(50, ct);
        }
    }

    // The server ends a session whose connection was closed on its own time,
    // later still on a busy machine: the count is read again until it falls
    // to zero, for at most ten seconds.
    private async Task<int> OpenTransactionsSettledAsync(string application, CancellationToken ct)
    {
        DateTime until = DateTime.UtcNow.AddSeconds(10);
        int open = await OpenTransactionsAsync(application, ct);
        while (open > 0 && DateTime.UtcNow < until)
        {
            await Task.Delay(100, ct);
            open = await OpenTransactionsAsync(application, ct);
        }

        return open;
    }

    private async Task<int> OpenTransactionsAsync(string application, CancellationToken ct)
    {
        await using var connection = new SqlConnection(sql.ConnectionString);
        await connection.OpenAsync(ct);
        await using var count = new SqlCommand("""
            SELECT COUNT(*)
            FROM sys.dm_tran_session_transactions t
            JOIN sys.dm_exec_sessions s ON s.session_id = t.session_id
            WHERE s.program_name = @Application
            """, connection);
        count.Parameters.AddWithValue("@Application", application);
        return (int)(await count.ExecuteScalarAsync(ct))!;
    }

    // A row a session still holds locked fails the count after two seconds
    // instead of waiting for it.
    private async Task<int> LedgerCountAsync(int id, CancellationToken ct)
    {
        await using var connection = new SqlConnection(sql.ConnectionString);
        await connection.OpenAsync(ct);
        await using var count = new SqlCommand($"SET LOCK_TIMEOUT 2000; SELECT COUNT(*) FROM {SqlServerFixture.LedgerTableName} WHERE Id = @Id", connection);
        count.Parameters.AddWithValue("@Id", id);
        return (int)(await count.ExecuteScalarAsync(ct))!;
    }

    private static ProcedureCall Booking(int id) =>
        new(SqlServerFixture.BookingProcedureName, [new CallInput("Id", Type("int"), id)], []);

    private static ProcedureCall Echo() =>
        new(
            SqlServerFixture.EchoProcedureName,
            [new CallInput("Input", Type("int"), 21), new CallInput("Label", Type("nvarchar(64)"), "abc")],
            [new CallOutput("Doubled", Type("int")), new CallOutput("LabelUpper", Type("nvarchar(64)"))]);

    private static SqlType Type(string text) => SqlType.TryParse(text, out SqlType? type) ? type : throw new ArgumentException(text);
}
