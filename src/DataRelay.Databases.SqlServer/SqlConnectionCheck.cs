using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using Microsoft.Data.SqlClient;

namespace DataRelay.Databases.SqlServer;

internal sealed class SqlConnectionCheck : IConnectionCheck
{
    // Out of the pool: a pooled connection opens without asking the server,
    // and a pool remembers a failure and repeats it for a while.
    public async Task<ConnectionAnswer> AskAsync(Secret connection, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(connection);

        string unpooled = new SqlConnectionStringBuilder(connection.Reveal()) { Pooling = false }.ConnectionString;
        await using var opened = new SqlConnection(unpooled);
        return await SqlCancellation.OpenAsync(opened, ct) is { } failed
            ? new ConnectionAnswer(SqlConnectionFailure.StandingOf(failed), failed.Message)
            : new ConnectionAnswer(ConnectionStanding.Online);
    }
}
