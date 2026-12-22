namespace DataRelay.Engine.Pieces;

// A connection as a person fills it in, field by field, without its password,
// which goes in and never comes back. Database is null when the connection
// names none; Login is null when it connects as the account DataRelay runs as.
// TrustCertificate accepts a server's certificate nobody vouches for.
public sealed record ConnectionParts(string Server, string? Database, string? Login, bool TrustCertificate);
