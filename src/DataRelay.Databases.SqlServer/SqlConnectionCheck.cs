using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using Microsoft.Data.SqlClient;

namespace DataRelay.Databases.SqlServer;

internal sealed class SqlConnectionCheck : IConnectionCheck
{
    // The longest the driver goes on by itself, whatever the connection says:
    // it may not stop when it is told to, and only so many can be opening.
    private const int LongestSeconds = 5;

    // Out of the pool: a pooled connection opens without asking the server,
    // and a pool remembers a failure and repeats it for a while. Tried once.
    internal static SqlConnectionStringBuilder Tried(Secret connection)
    {
        var tried = new SqlConnectionStringBuilder(connection.Reveal()) { Pooling = false, ConnectRetryCount = 0 };
        tried.ConnectTimeout = tried.ConnectTimeout is 0 or > LongestSeconds ? LongestSeconds : tried.ConnectTimeout;
        return tried;
    }

    public async Task<ConnectionAnswer> AskAsync(Secret connection, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(connection);

        await using var opened = new SqlConnection(Tried(connection).ConnectionString);
        return await SqlCancellation.OpenAsync(opened, ct) is { } failed
            ? new ConnectionAnswer(SqlConnectionFailure.StandingOf(failed), failed.Message)
            : new ConnectionAnswer(ConnectionStanding.Online);
    }
}
