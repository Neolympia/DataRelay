namespace DataRelay.Engine.Secrets;

// A credential as kept: how to connect, and the database provider it was set
// for, written when it was set rather than guessed from the stations naming
// it, so a station on another provider is told so instead of sending its
// procedures where they cannot run.
public sealed class Credential
{
    public Credential(string provider, Secret connection)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        ArgumentNullException.ThrowIfNull(connection);
        Provider = provider;
        Connection = connection;
    }

    // The provider's name, as the catalog has it.
    public string Provider { get; }

    public Secret Connection { get; }
}
