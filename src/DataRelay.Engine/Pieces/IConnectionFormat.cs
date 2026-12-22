using DataRelay.Engine.Secrets;

namespace DataRelay.Engine.Pieces;

// Whether a value reads as a connection string to a server, asked before it is kept, so
// a mistyped one is refused where it was typed rather than at the next apply.
// The answer is only what kind of fault: the database driver's own message
// may quote the value.
public interface IConnectionFormat
{
    ConnectionFault FaultIn(Secret connection);

    // What in it names the server, the database and the login, for the logs
    // to hide (LogAliases); nothing for a value that does not read.
    IReadOnlyList<string> NamesIn(Secret connection);

    // The connection string these parts make, its password null without a
    // login.
    Secret Compose(ConnectionParts parts, Secret? password);

    // The connection in its parts, null for a value that does not read.
    ConnectionReading? Read(Secret connection);
}
