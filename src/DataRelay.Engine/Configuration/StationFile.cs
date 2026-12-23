using System.Text.Json;
using DataRelay.Contracts;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using DataRelay.Engine.Validation;

namespace DataRelay.Engine.Configuration;

// A station's file: encrypted with the data key, and turned here from text into
// a validated model. Every failure along the way comes back as a
// ConfigurationError so the caller has one shape to report, whether the file
// would not open, was malformed or merely wrong.
public static class StationFile
{
    // The files as they are edited, which the engine never runs.
    public static SealedFolder SealedIn(string folder, DataSeal seal) => new(folder, "station", seal);

    // Beside them, what was applied and not taken offline since: all a start
    // runs. Sealed for a purpose of its own, so a file that was only saved,
    // copied here, does not open.
    public static SealedFolder OnlineSealedIn(string folder, DataSeal seal) => new(OnlineIn(folder), "online station", seal);

    public static string OnlineIn(string folder) => Path.Combine(folder, "online");

    public static ConfigurationError Unreadable(string file)
    {
        const string Detail = "it will not open here: another key, damaged, or out of reach";
        return new ConfigurationError("$", StationCodes.FileUnreadable, $"Cannot read '{file}': {Detail}", new Dictionary<string, object> { ["file"] = file, ["detail"] = Detail });
    }

    public static StationParseResult Parse(string json, PieceCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentNullException.ThrowIfNull(catalog);

        StationConfig? config;
        try
        {
            config = StationConfigJson.Deserialize(json);
        }
        // Only a JSON error is the file's fault. Anything else thrown here
        // is a defect of the reader, and a catch-all would pass it off as a
        // mistake in the file.
        catch (JsonException ex)
        {
            return Failure(ex.Path ?? "$", StationCodes.FileInvalidJson, $"Invalid JSON: {ex.Message}", new Dictionary<string, object> { ["detail"] = ex.Message });
        }

        if (config is null)
        {
            return Failure("$", StationCodes.FileNoStation, "The file holds no station.");
        }

        return StationParser.Parse(config, catalog);
    }

    private static StationParseResult Failure(string path, string code, string message, IReadOnlyDictionary<string, object>? values = null)
    {
        return new StationParseResult(null, [new ConfigurationError(path, code, message, values)], []);
    }
}
