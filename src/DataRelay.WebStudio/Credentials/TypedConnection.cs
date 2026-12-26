using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Credentials;

// A connection as somebody typed it, to keep or only to try: the whole
// connection string in Value, or else its parts, which the provider puts
// together. A class, not a record: a record prints its fields, and this holds
// a password.
public sealed class TypedConnection
{
    public string? Provider { get; init; }

    public string? Value { get; init; }

    public string? Server { get; init; }

    public string? Database { get; init; }

    public string? Login { get; init; }

    public string? Password { get; init; }

    public bool TrustCertificate { get; init; }

    // The connection and its provider, or why it is none; a refusal repeats
    // nothing that was typed.
    internal (IDatabaseProvider Provider, Secret Connection)? Read(PieceCatalog catalog, out Reply? refused)
    {
        refused = null;
        bool inParts = string.IsNullOrEmpty(Value) && !(string.IsNullOrWhiteSpace(Server) && string.IsNullOrWhiteSpace(Database));
        if (!inParts && string.IsNullOrEmpty(Value))
        {
            refused = No(new Refusal("credentials.valueMissing", "A credential needs a value."));
            return null;
        }

        if (catalog.Provider(Provider) is not { } chosen)
        {
            refused = No(new Refusal("credentials.providerUnknown", "Choose the database provider the credential connects to."));
            return null;
        }

        if (inParts && (string.IsNullOrWhiteSpace(Server) || string.IsNullOrWhiteSpace(Database)))
        {
            refused = No(new Refusal("credentials.partsMissing", "Write both the server and the database."));
            return null;
        }

        if (inParts && !string.IsNullOrWhiteSpace(Login) && string.IsNullOrEmpty(Password))
        {
            refused = No(new Refusal("credentials.passwordMissing", "Write the login's password."));
            return null;
        }

        Secret connection = inParts ? Composed(chosen.Format) : new Secret(Value!);
        refused = chosen.Format.FaultIn(connection) switch
        {
            ConnectionFault.Malformed => No(new Refusal("credentials.valueMalformed", "That is not a connection string.")),
            ConnectionFault.Unencrypted => No(new Refusal("credentials.valueUnencrypted", "The connection string turns encryption off; a credential always connects encrypted.")),
            ConnectionFault.RunsAsDataRelay => No(new Refusal("credentials.valueRunsAsDataRelay", "The connection string asks for LocalDB, a user instance or a database file, which would run as DataRelay's own account; name a database server that runs on its own.")),
            _ => null
        };
        return refused is null ? (chosen, connection) : null;
    }

    private Secret Composed(IConnectionFormat format)
    {
        string? login = string.IsNullOrWhiteSpace(Login) ? null : Login.Trim();
        return format.Compose(
            new ConnectionParts(Server!.Trim(), Database!.Trim(), login, TrustCertificate),
            login is null ? null : new Secret(Password!));
    }

    private static Reply No(Refusal refusal) => Reply.No(refusal, StatusCodes.Status400BadRequest);
}
