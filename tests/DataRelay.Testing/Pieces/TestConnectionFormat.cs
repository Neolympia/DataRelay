using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;

namespace DataRelay.Testing;

// The test provider's connection: server, database, login and password,
// apart by semicolons, unlike any real driver's string; a fifth part
// "plain" asks for no encryption.
public sealed class TestConnectionFormat : IConnectionFormat
{
    public ConnectionFault FaultIn(Secret connection) =>
        Parts(connection) is not null ? ConnectionFault.None
        : connection.Reveal().EndsWith(";plain", StringComparison.Ordinal) && Parts(new Secret(connection.Reveal()[..^";plain".Length])) is not null ? ConnectionFault.Unencrypted
        : ConnectionFault.Malformed;

    public IReadOnlyList<string> NamesIn(Secret connection) => Parts(connection) is { } parts ? parts[..3] : [];

    // Without a login, the account DataRelay runs as is written "-".
    public Secret Compose(ConnectionParts parts, Secret? password)
    {
        ArgumentNullException.ThrowIfNull(parts);
        return new Secret($"{parts.Server};{parts.Database};{parts.Login ?? "-"};{password?.Reveal() ?? "-"}");
    }

    public ConnectionReading? Read(Secret connection) => Parts(connection) is [var server, var database, var login, _]
        ? new ConnectionReading(new ConnectionParts(server, database, login == "-" ? null : login, TrustCertificate: false), HoldsMore: false)
        : null;

    private static string[]? Parts(Secret connection) =>
        connection.Reveal().Split(';') is { Length: 4 } parts && parts.All(part => part.Length > 0) ? parts : null;
}
