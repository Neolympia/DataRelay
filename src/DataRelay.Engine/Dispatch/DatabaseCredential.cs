using System.Diagnostics.CodeAnalysis;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using DataRelay.Engine.Validation;

namespace DataRelay.Engine.Dispatch;

// The connection a station's database runs with: its credential's, when the
// credential is kept and was set for the provider the station names. A
// connection string of one kind of database handed to another's driver would
// fail at every run, or reach a server nobody meant.
public static class DatabaseCredential
{
    // The connection, or why there is none at the field naming the
    // credential, from one reading of it: a credential set again in between
    // two readings could otherwise give a reason that no longer holds. The
    // catalog names the provider the credential was set for to a person;
    // one no longer compiled in is named as it was kept.
    public static bool TryConnectionOf(
        DatabaseLink database,
        ISecretResolver secrets,
        PieceCatalog catalog,
        [NotNullWhen(true)] out Secret? connection,
        [NotNullWhen(false)] out ConfigurationError? problem)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(secrets);
        ArgumentNullException.ThrowIfNull(catalog);

        Credential? credential = secrets.Resolve(database.Credential);
        if (credential is not null && credential.Provider == database.Provider.Name)
        {
            (connection, problem) = (credential.Connection, null);
            return true;
        }

        connection = null;
        if (credential is null)
        {
            problem = secrets.StateOf(database.Credential) == SealedState.Unreadable ? Unreadable(database.Credential) : NotSet(database.Credential);
            return false;
        }

        IDatabaseProvider? kept = catalog.Provider(credential.Provider);
        string keptTitle = kept?.Title ?? credential.Provider;
        string title = database.Provider.Title;
        problem = new ConfigurationError(
            DatabaseLink.CredentialPath,
            SecretCodes.SecretOtherProvider,
            $"Secret '{database.Credential}' was set for {keptTitle}, and this station's database is on {title}; set it again for {title}, or use another credential.",
            new Dictionary<string, object>
            {
                ["name"] = database.Credential,
                ["kept"] = kept?.Label ?? credential.Provider,
                ["provider"] = database.Provider.Label
            });
        return false;
    }

    private static ConfigurationError Unreadable(string name) => new(
        DatabaseLink.CredentialPath,
        SecretCodes.SecretUnreadable,
        $"Secret '{name}' cannot be read on this computer or by this account; set it again.",
        new Dictionary<string, object> { ["name"] = name });

    // Both ways in: the page, and the command for an installation without it,
    // which works only under the account whose key it is.
    private static ConfigurationError NotSet(string name) => new(
        DatabaseLink.CredentialPath,
        SecretCodes.SecretNotSet,
        $"The connection of database '{name}' is not set; set it under Databases, beside the stations, or with DataRelay credentials set {name}.",
        new Dictionary<string, object> { ["name"] = name });
}
