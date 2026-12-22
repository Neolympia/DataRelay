namespace DataRelay.Engine.Pieces;

// How a connection stands, and the database driver's message when it did not
// open: it may name the server and the login, never the password.
public sealed record ConnectionAnswer(ConnectionStanding Standing, string? Detail = null);
