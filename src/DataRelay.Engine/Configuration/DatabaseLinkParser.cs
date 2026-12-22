using DataRelay.Contracts;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using DataRelay.Engine.Validation;

namespace DataRelay.Engine.Configuration;

// The station's "database" part: which provider runs its procedures, named
// by its section, which the provider reads, and the credential it connects
// with, which the engine reads whatever the provider.
public static class DatabaseLinkParser
{
    private static readonly LinkPart Part = new(
        "Database",
        StationCodes.StationDatabaseMissing,
        sections => $"Database connection missing: the station needs a \"database\" part with one of these sections: {sections}.",
        StationCodes.StationDatabaseMany,
        count => $"The \"database\" part holds {count} sections; the procedures of a station run on one database.",
        StationCodes.StationDatabaseUnknown,
        written => $"'{written}' is not a database DataRelay can run procedures on yet.");

    // Where validation names the provider's section, so that the page names
    // a problem by the words its form shows.
    public static string SectionPath(IDatabaseProvider provider) => LinkSection.PathOf(Part, provider);

    // The provider, its connection and the credential, or null with the
    // reasons in errors. The section and the credential are read apart, so a
    // station wrong in both, or without the part at all, is told both at
    // once.
    public static DatabaseLink? Parse(
        DatabaseConfig? database,
        PieceCatalog catalog,
        List<ConfigurationError> errors)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        var picked = LinkSection.Pick(database?.Sections, catalog.Providers, Part, errors);
        DatabaseConnection? connection = picked is var (provider, section, path) ? LinkSection.Read(provider, section, path, errors) : null;
        string? credential = Credential(database?.Credential, errors);
        return picked is { } pick && connection is not null && credential is not null
            ? new DatabaseLink(pick.Piece, connection, credential)
            : null;
    }

    // The provider the part's one section names, whatever the section
    // holds; null when the part names none, or more than one.
    public static IDatabaseProvider? ProviderOf(DatabaseConfig? database, PieceCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        return LinkSection.Find(database?.Sections, catalog.Providers, Part)?.Piece;
    }

    // The part as the studio writes it, for comparing two files by what they
    // say.
    public static DatabaseConfig Rewritten(DatabaseConfig database, PieceCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(catalog);

        return database.Sections is null
            ? database
            : database with { Sections = LinkSection.Rewritten(database.Sections, catalog.Providers) };
    }

    // The name picks the file the credential is kept in, so it holds only
    // what every file system takes the same way and nothing that could leave
    // the folder. Case does not tell names apart: every spelling reaches one
    // file.
    private static string? Credential(string? written, List<ConfigurationError> errors)
    {
        string credential = FieldRules.Required(written, DatabaseLink.CredentialPath, errors);
        if (credential.Length == 0)
        {
            return null;
        }

        if (!SealedSecrets.IsValidName(credential))
        {
            errors.Add(new ConfigurationError(
                DatabaseLink.CredentialPath,
                StationCodes.StationConnectionNameInvalid,
                $"'{credential}' may hold only letters, digits and underscores, up to {SealedSecrets.MaxNameLength} of them, since it names the file the credential is kept in.",
                new Dictionary<string, object> { ["name"] = credential }));
            return null;
        }

        return credential;
    }
}
