using DataRelay.Contracts;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Validation;

namespace DataRelay.WebStudio.Stations;

// What the station files say about each other and about themselves, beyond
// what the engine checks of one station alone: the files read together, their
// names, a name two files claim, a credential spelt two ways.
public sealed class StationChecks(StationFolder folder, PieceCatalog catalog)
{
    // Every file's claims by its id, none for one that will not open. One text
    // is held at a time: together they may be more than the memory of the
    // process the stations run in should hold.
    public async Task<Dictionary<string, StationClaims>> ClaimsAsync(CancellationToken ct)
    {
        Dictionary<string, StationClaims> claims = new(StringComparer.OrdinalIgnoreCase);
        foreach (string id in folder.Ids())
        {
            claims[id] = ClaimsOf(StationReader.Read(await folder.ReadAsync(id, ct)));
        }

        return claims;
    }

    public static StationClaims ClaimsOf(StationConfig? config) => new(config?.Name, config?.Database?.Credential);

    public IReadOnlyList<ConfigurationError> Problems(string text) => StationFile.Parse(text, catalog).Errors;

    public IReadOnlyList<ConfigurationError> Problems(string id, string? text) =>
        text is null ? UnreadableIf(id) : Problems(text);

    public IReadOnlyList<ConfigurationError> UnreadableIf(string id) =>
        folder.Holds(id) ? [StationFile.Unreadable(StationId.FileName(id))] : [];

    // Two files claiming one station name cannot both run, so neither can be
    // applied, and the editor says so as soon as the second is saved.
    public static ErrorList Clashes(string id, string? name, IReadOnlyDictionary<string, StationClaims> claims)
    {
        ArgumentNullException.ThrowIfNull(claims);
        ErrorList errors = [];
        if (string.IsNullOrWhiteSpace(name))
        {
            return errors;
        }

        List<string> others = [.. claims
            .Where(pair => !pair.Key.Equals(id, StringComparison.OrdinalIgnoreCase) && string.Equals(pair.Value.Name, name, StringComparison.OrdinalIgnoreCase))
            .Select(pair => StationId.FileName(pair.Key))];

        if (others.Count > 0)
        {
            string list = string.Join(", ", others);
            errors.Add(new ConfigurationError(
                "Name",
                StationCodes.StationNameClash,
                $"Station name '{name}' is also used by {list}.",
                new Dictionary<string, object> { ["name"] = name, ["others"] = list }));
        }

        return errors;
    }

    // Case does not tell credentials apart, so two spellings of one name are
    // one credential; the person who wrote them may have meant two.
    public static ErrorList OtherSpellings(string id, string? credential, IReadOnlyDictionary<string, StationClaims> claims)
    {
        ArgumentNullException.ThrowIfNull(claims);
        ErrorList warnings = [];
        if (string.IsNullOrWhiteSpace(credential))
        {
            return warnings;
        }

        foreach ((string other, StationClaims claim) in claims.Where(pair => !pair.Key.Equals(id, StringComparison.OrdinalIgnoreCase)))
        {
            if (claim.Credential is { } spelt
                && spelt.Equals(credential, StringComparison.OrdinalIgnoreCase)
                && !spelt.Equals(credential, StringComparison.Ordinal))
            {
                warnings.Add(new ConfigurationError(
                    DatabaseLink.CredentialPath,
                    StationErrorCodes.CredentialSpellings,
                    $"'{credential}' and '{spelt}' in {StationId.FileName(other)} are the same credential, since case does not tell names apart; write them alike.",
                    new Dictionary<string, object> { ["credential"] = credential, ["spelt"] = spelt, ["file"] = StationId.FileName(other) }));
            }
        }

        return warnings;
    }
}
