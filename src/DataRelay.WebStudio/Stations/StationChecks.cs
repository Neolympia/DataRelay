using DataRelay.Engine.Configuration;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Validation;

namespace DataRelay.WebStudio.Stations;

// What the station files say about each other and about themselves, beyond
// what the engine checks of one station alone: the files read together, their
// names, a name two files claim, a credential spelt two ways.
public sealed class StationChecks(StationFolder folder, PieceCatalog catalog)
{
    // Every file by its id, with null for one that will not open.
    public async Task<Dictionary<string, string?>> ReadAllAsync(CancellationToken ct)
    {
        Dictionary<string, string?> texts = new(StringComparer.OrdinalIgnoreCase);
        foreach (string id in folder.Ids())
        {
            texts[id] = await folder.ReadAsync(id, ct);
        }

        return texts;
    }

    public async Task<Dictionary<string, string?>> NamesAsync(CancellationToken ct) => NamesIn(await ReadAllAsync(ct));

    public static Dictionary<string, string?> NamesIn(IReadOnlyDictionary<string, string?> texts) =>
        texts.ToDictionary(pair => pair.Key, pair => StationReader.NameIn(pair.Value), StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<ConfigurationError> Problems(string text) => StationFile.Parse(text, catalog).Errors;

    public IReadOnlyList<ConfigurationError> Problems(string id, string? text) =>
        text is null ? UnreadableIf(id) : Problems(text);

    public IReadOnlyList<ConfigurationError> UnreadableIf(string id) =>
        folder.Holds(id) ? [StationFile.Unreadable(StationId.FileName(id))] : [];

    // Two files claiming one station name cannot both run; the engine leaves
    // both out at start, so the editor says so as soon as the second is saved.
    public static IEnumerable<ConfigurationError> Clashes(string id, string? name, IReadOnlyDictionary<string, string?> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (string.IsNullOrWhiteSpace(name))
        {
            yield break;
        }

        List<string> others = [.. names
            .Where(pair => !pair.Key.Equals(id, StringComparison.OrdinalIgnoreCase) && string.Equals(pair.Value, name, StringComparison.OrdinalIgnoreCase))
            .Select(pair => StationId.FileName(pair.Key))];

        if (others.Count > 0)
        {
            string list = string.Join(", ", others);
            yield return new ConfigurationError(
                "Name",
                StationCodes.StationNameClash,
                $"Station name '{name}' is also used by {list}.",
                new Dictionary<string, object> { ["name"] = name, ["others"] = list });
        }
    }

    // Case does not tell credentials apart, so two spellings of one name are
    // one credential; the person who wrote them may have meant two.
    public static IEnumerable<ConfigurationError> OtherSpellings(string id, string? credential, IReadOnlyDictionary<string, string?> texts)
    {
        ArgumentNullException.ThrowIfNull(texts);
        if (string.IsNullOrWhiteSpace(credential))
        {
            yield break;
        }

        foreach ((string other, string? text) in texts.Where(pair => !pair.Key.Equals(id, StringComparison.OrdinalIgnoreCase)))
        {
            if (StationReader.Read(text)?.Database?.Credential is { } spelt
                && spelt.Equals(credential, StringComparison.OrdinalIgnoreCase)
                && !spelt.Equals(credential, StringComparison.Ordinal))
            {
                yield return new ConfigurationError(
                    DatabaseLink.CredentialPath,
                    StationErrorCodes.CredentialSpellings,
                    $"'{credential}' and '{spelt}' in {StationId.FileName(other)} are the same credential, since case does not tell names apart; write them alike.",
                    new Dictionary<string, object> { ["credential"] = credential, ["spelt"] = spelt, ["file"] = StationId.FileName(other) });
            }
        }
    }
}
