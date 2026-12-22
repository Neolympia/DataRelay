namespace DataRelay.Engine.Pieces;

// What a database answered when asked to open a connection.
public enum ConnectionStanding
{
    Online,

    // Nothing answered, or not in time.
    Unreachable,

    // The server answered with a certificate this computer does not trust.
    CertificateRefused,

    // The server turned the login away: asking again with the same one may
    // lock it.
    LoginRefused,

    // The login is good, but the database is missing or not its to open.
    DatabaseRefused
}
