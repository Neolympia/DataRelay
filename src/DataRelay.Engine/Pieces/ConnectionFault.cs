namespace DataRelay.Engine.Pieces;

// What is wrong with a connection string, as its provider's format reads it.
public enum ConnectionFault
{
    None,

    // It does not read as a connection string to a server.
    Malformed,

    // It reads, but asks for the connection to travel unencrypted.
    Unencrypted,

    // It reads, but has a database engine start, or a database file opened,
    // by the account DataRelay runs as.
    RunsAsDataRelay
}
