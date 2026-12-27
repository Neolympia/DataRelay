using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using Microsoft.Data.SqlClient;

namespace DataRelay.Databases.SqlServer;

internal sealed class SqlConnectionFormat : IConnectionFormat
{
    private static readonly char[] HostEnds = ['\\', ','];

    // Encrypt=False (or Optional, No) is refused: the login's password and
    // the plant's data would cross the network in clear. A server whose
    // certificate nobody signed still encrypts with TrustServerCertificate.
    public ConnectionFault FaultIn(Secret connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (Read(connection) is not { } builder || string.IsNullOrWhiteSpace(builder.DataSource))
        {
            return ConnectionFault.Malformed;
        }

        return builder.Encrypt == SqlConnectionEncryptOption.Optional ? ConnectionFault.Unencrypted
            : RunsAsDataRelay(builder) ? ConnectionFault.RunsAsDataRelay
            : ConnectionFault.None;
    }

    // LocalDB and a user instance start SQL Server's process as whoever
    // connects, which there is its administrator, and a file attached may be
    // anybody's: whoever sets a credential could have their own procedures
    // run commands as the account DataRelay runs as, which opens the data key.
    private static bool RunsAsDataRelay(SqlConnectionStringBuilder builder) =>
        builder.UserInstance
        || builder.AttachDBFilename.Length > 0
        || new[] { builder.DataSource, builder.FailoverPartner }.Any(server => server.Contains("(localdb)", StringComparison.OrdinalIgnoreCase));

    // As SqlClient's errors repeat them: the server as written and its host
    // alone, the failover partner, the database, the login, which with
    // integrated security is the account DataRelay runs as.
    public IReadOnlyList<string> NamesIn(Secret connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (Read(connection) is not { } builder)
        {
            return [];
        }

        string[] names =
        [
            builder.DataSource, HostOf(builder.DataSource), builder.FailoverPartner, HostOf(builder.FailoverPartner),
            builder.InitialCatalog, builder.UserID, .. OwnLogins(builder)
        ];
        return [.. names
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    // A service's own account goes over the network as its computer's.
    private static string[] OwnLogins(SqlConnectionStringBuilder builder) => builder.IntegratedSecurity
        ? [$@"{Environment.UserDomainName}\{Environment.UserName}", $"{Environment.MachineName}$"]
        : [];

    public Secret Compose(ConnectionParts parts, Secret? password)
    {
        ArgumentNullException.ThrowIfNull(parts);
        var builder = new SqlConnectionStringBuilder { DataSource = parts.Server };
        if (parts.Database is not null)
        {
            builder.InitialCatalog = parts.Database;
        }

        if (parts.Login is null)
        {
            builder.IntegratedSecurity = true;
        }
        else
        {
            builder.UserID = parts.Login;
            builder.Password = password?.Reveal() ?? string.Empty;
        }

        if (parts.TrustCertificate)
        {
            builder.TrustServerCertificate = true;
        }

        return new Secret(builder.ConnectionString);
    }

    ConnectionReading? IConnectionFormat.Read(Secret connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (Read(connection) is not { } builder)
        {
            return null;
        }

        var parts = new ConnectionParts(
            builder.DataSource,
            builder.InitialCatalog.Length == 0 ? null : builder.InitialCatalog,
            builder.IntegratedSecurity || builder.UserID.Length == 0 ? null : builder.UserID,
            builder.TrustServerCertificate);
        Secret again = Compose(parts, builder.Password.Length == 0 ? null : new Secret(builder.Password));
        return new ConnectionReading(parts, HoldsMore: !builder.EquivalentTo(new SqlConnectionStringBuilder(again.Reveal())));
    }

    // The connection string's keywords, or null when SqlClient cannot read
    // them.
    private static SqlConnectionStringBuilder? Read(Secret connection)
    {
        try
        {
            return new SqlConnectionStringBuilder(connection.Reveal());
        }
        catch (Exception e) when (e is ArgumentException or FormatException or KeyNotFoundException or InvalidOperationException or OverflowException)
        {
            return null;
        }
    }

    // "tcp:host\instance,1433" names the host "host".
    private static string HostOf(string server)
    {
        string host = server.Trim();
        int protocol = host.IndexOf(':', StringComparison.Ordinal);
        if (protocol is > 0 and <= 5 && !host[..protocol].Any(char.IsDigit))
        {
            host = host[(protocol + 1)..];
        }

        int end = host.IndexOfAny(HostEnds);
        return end < 0 ? host : host[..end];
    }
}
