using System.Data;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace DataRelay.Databases.SqlServer;

// Calls a stored procedure over ADO.NET, one pooled connection per call, with
// the parameters its signature names in the file. The command timeout is
// disabled on purpose; the block's own timeout is the single authority on how
// long a call may take. The procedure's return value is not read: a procedure
// reports an error with THROW, or RAISERROR at severity 11 or above, which
// reach the engine as an exception. The connection string is used as written:
// SQL Server's own messages follow the session's language, and forcing English
// here would also change how the plant's procedures read dates written as text.
internal sealed partial class SqlProcedureExecutor(Secret connectionString, ILogger<SqlProcedureExecutor> logger) : IProcedureExecutor
{
    // A server that has just answered rolls back at once; this only bounds
    // one that stopped answering in between.
    private const int RollBackSeconds = 5;

    internal bool ConnectsWith(Secret other) => connectionString.Reveal() == other.Reveal();

    public async Task<IReadOnlyList<object?>> CallAsync(ProcedureCall request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var connection = new SqlConnection(connectionString.Reveal());
        if (await SqlCancellation.OpenAsync(connection, ct) is { } unreachable)
        {
            throw new TransactionException(new TransactionError(ErrorCode.DatabaseUnreachable, unreachable.Message), unreachable);
        }

#pragma warning disable CA2100 // A stored procedure's name travels as an RPC name, never as SQL text
        await using var command = new SqlCommand(request.Procedure, connection)
#pragma warning restore CA2100
        {
            CommandType = CommandType.StoredProcedure,
            CommandTimeout = 0
        };

        foreach (CallInput input in request.Inputs)
        {
            command.Parameters.Add(Parameter(input.Parameter, input.Type, ParameterDirection.Input)).Value = input.Value ?? DBNull.Value;
        }

        var outputs = new SqlParameter[request.Outputs.Count];
        for (int i = 0; i < request.Outputs.Count; i++)
        {
            CallOutput output = request.Outputs[i];
            outputs[i] = command.Parameters.Add(Parameter(output.Parameter, output.Type, ParameterDirection.Output));
        }

        try
        {
            await command.ExecuteNonQueryAsync(ct);
        }
        catch (Exception ex) when (SqlCancellation.Is(ex, ct))
        {
            // Given up, maybe because the server is what is slow, so nothing
            // more is asked of it: the pool closes its connections instead of
            // keeping them (SqlClient names no single one), this one included
            // when it is disposed, and the server rolls back whatever the
            // ended session held open.
            SqlConnection.ClearPool(connection);
            throw new OperationCanceledException(ct);
        }
        // A session the server ended mid-call lands here too: the procedure
        // may have committed first, so it is never DatabaseUnreachable, which
        // tells the PLC the call never reached the server.
        catch (SqlException ex)
        {
            await RollBackAsync(connection);
            throw new TransactionException(new TransactionError(ErrorCode.ProcedureFailed, ex.Message), ex);
        }

        Log.Executed(logger, request.Procedure);
        return [.. outputs.Select(SqlOutput.Value)];
    }

    // A procedure that failed inside a database transaction of its own leaves
    // it open unless it rolled back itself, and the pool would keep it, with
    // its locks, until it hands the connection out again. The server has just
    // answered, so it is asked to roll back now; a connection the error broke
    // has no session left to roll back.
    private async Task RollBackAsync(SqlConnection connection)
    {
        if (connection.State != ConnectionState.Open)
        {
            return;
        }

        await using var rollback = new SqlCommand("IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION", connection) { CommandTimeout = RollBackSeconds };
        try
        {
            await rollback.ExecuteNonQueryAsync(CancellationToken.None);
        }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException)
        {
            // Ending the session for good rolls it back on the server.
            Log.RollBackFailed(logger, ex.Message);
            SqlConnection.ClearPool(connection);
        }
    }

    // A parameter as the signature declares it. A variable-length type needs
    // its size even as an output, and "max" is -1 to SqlClient. Every type
    // here is one SQL Server's own types read: the station was read by them,
    // so another is a station handed to the wrong provider.
    private static SqlParameter Parameter(string name, ParameterType written, ParameterDirection direction)
    {
        SqlType type = written as SqlType
            ?? throw new InvalidOperationException($"@{name} has a type SQL Server did not read: {written}.");
        var parameter = new SqlParameter("@" + name, type.DbType) { Direction = direction };
        if (type.Family is ValueFamily.Text or ValueFamily.Binary)
        {
            parameter.Size = type.Length ?? -1;
        }
        else if (type.Precision is { } precision)
        {
            parameter.Precision = precision;
            parameter.Scale = type.Scale ?? 0;
        }

        return parameter;
    }

    private static partial class Log
    {
        [LoggerMessage(3000, LogLevel.Debug, "Executed {Procedure}.")]
        public static partial void Executed(ILogger logger, string procedure);

        [LoggerMessage(3001, LogLevel.Warning, "The rollback after a failed procedure failed; its session is closed instead: {Detail}")]
        public static partial void RollBackFailed(ILogger logger, string detail);
    }
}
