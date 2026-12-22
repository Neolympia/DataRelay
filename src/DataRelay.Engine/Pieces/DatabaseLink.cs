namespace DataRelay.Engine.Pieces;

// Where a station's procedures run: the provider, the connection it read
// from the station's section, and the credential that holds how to connect,
// named and never carried. Two links are equal when all three are, the
// provider as one piece of the catalog.
public sealed record DatabaseLink(IDatabaseProvider Provider, DatabaseConnection Connection, string Credential)
{
    // Where in the station file the credential is named, whatever the
    // provider, for an error that points there.
    public const string CredentialPath = "Database.Credential";
}
