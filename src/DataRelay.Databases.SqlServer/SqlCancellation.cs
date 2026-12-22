using Microsoft.Data.SqlClient;

namespace DataRelay.Databases.SqlServer;

// SqlClient reports a cancelled call as a SqlException rather than an
// OperationCanceledException, and now and then, at one moment of the call
// (about once in a hundred), as an InvalidOperationException ("Operation
// cancelled by user"). Telling the two apart matters: one is the caller's
// timeout doing its job, the other is the database saying no.
internal static class SqlCancellation
{
    public static bool Is(Exception exception, CancellationToken ct) =>
        exception is SqlException or InvalidOperationException && ct.IsCancellationRequested;

    // Opens the connection: null once open, or why it did not, a cancellation
    // thrown as one. A pool that hands out no connection in time says so with
    // an InvalidOperationException rather than a SqlException: the database
    // is as out of reach as a server that does not answer.
    public static async Task<Exception?> OpenAsync(SqlConnection connection, CancellationToken ct)
    {
        try
        {
            await connection.OpenAsync(ct);
            return null;
        }
        catch (Exception ex) when (Is(ex, ct))
        {
            throw new OperationCanceledException(ct);
        }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException)
        {
            return ex;
        }
    }
}
