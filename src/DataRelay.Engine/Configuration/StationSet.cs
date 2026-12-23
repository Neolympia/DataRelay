using System.Text;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using DataRelay.Engine.Validation;

namespace DataRelay.Engine.Configuration;

// Every station a start runs, one encrypted file each: those applied and not
// taken offline since, with the text they were applied with. A file saved and
// never applied is not among them, or a restart would put on the plant what
// nobody decided to run. A broken file does not take the others down with it:
// the stations that are sound go into Stations, and whatever is wrong with the
// rest goes into Errors.
public sealed record StationSet(
    IReadOnlyList<Station> Stations,
    IReadOnlyDictionary<string, StationSource> Sources,
    IReadOnlyList<StationLoadError> Errors)
{
    // The ceiling the process is sized for, since each station holds a PLC
    // session and database connections. It can be this high because a transaction
    // waiting for its start is an asynchronous state machine, not a thread.
    public const int MaxStations = 256;

    private static readonly IReadOnlyDictionary<string, StationSource> Empty = new Dictionary<string, StationSource>();

    // The file a station came from, where a problem found later, such as a
    // missing credential, points.
    public string FileOf(Station station)
    {
        ArgumentNullException.ThrowIfNull(station);
        return Sources[station.Name].File;
    }

    public static ConfigurationError TooMany(int count) => new(
        "$",
        StationCodes.StationSetTooMany,
        $"DataRelay runs at most {MaxStations} stations; this folder holds {count} files.",
        new Dictionary<string, object> { ["max"] = MaxStations, ["count"] = count });

    // folder is the one the stations are edited in, which holds what runs in
    // a folder of its own.
    public static StationSet Load(string folder, DataSeal seal, PieceCatalog catalog)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentNullException.ThrowIfNull(catalog);

        if (!Directory.Exists(folder))
        {
            return new StationSet([], Empty, [new StationLoadError(folder, StationFile.Unreadable(folder))]);
        }

        SealedFolder files = StationFile.OnlineSealedIn(folder, seal);
        IReadOnlyList<string> names = files.Names();
        if (names.Count > MaxStations)
        {
            return new StationSet([], Empty, [new StationLoadError(StationFile.OnlineIn(folder), TooMany(names.Count))]);
        }

        List<(Station Station, StationSource Source)> loaded = [];
        List<StationLoadError> errors = [];

        // A station left in clear beside the others must neither run nor
        // quietly vanish, so it is reported and never read.
        foreach (string plain in Directory.GetFiles(folder, "*.json").Order(StringComparer.Ordinal))
        {
            errors.Add(new StationLoadError(plain, new ConfigurationError(
                "$",
                StationCodes.FileInClear,
                $"'{Path.GetFileName(plain)}' is not encrypted and is ignored: import it with DataRelay stations import.",
                new Dictionary<string, object> { ["file"] = Path.GetFileName(plain) })));
        }

        foreach (string name in names)
        {
            string file = files.PathOf(name);
            if (files.Open(name) is not (SealedState.Sealed, { } value))
            {
                errors.Add(new StationLoadError(file, StationFile.Unreadable(file)));
                continue;
            }

            string json = Encoding.UTF8.GetString(value);
            StationParseResult result = StationFile.Parse(json, catalog);
            if (result.Succeeded)
            {
                loaded.Add((result.Station, new StationSource(file, json)));
            }
            else
            {
                errors.AddRange(result.Errors.Select(error => new StationLoadError(file, error)));
            }
        }

        // Names are what the studio, the logs and the audit trail refer to.
        // When two files claim the same one neither can be trusted to be the
        // station meant, so neither runs.
        HashSet<string> clashing = new(StringComparer.OrdinalIgnoreCase);
        foreach (IGrouping<string, (Station Station, StationSource Source)> clash in loaded
            .GroupBy(entry => entry.Station.Name, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1))
        {
            clashing.Add(clash.Key);
            foreach ((Station _, StationSource source) in clash)
            {
                string file = source.File;
                string others = string.Join(", ", clash.Select(entry => Path.GetFileName(entry.Source.File)).Where(name => name != Path.GetFileName(file)));
                errors.Add(new StationLoadError(
                    file,
                    new ConfigurationError(
                        "Name",
                        StationCodes.StationNameClash,
                        $"Station name '{clash.Key}' is also used by {others}.",
                        new Dictionary<string, object> { ["name"] = clash.Key, ["others"] = others })));
            }
        }

        List<(Station Station, StationSource Source)> sound = [.. loaded.Where(entry => !clashing.Contains(entry.Station.Name))];
        return new StationSet(
            [.. sound.Select(entry => entry.Station)],
            sound.ToDictionary(entry => entry.Station.Name, entry => entry.Source, StringComparer.OrdinalIgnoreCase),
            errors);
    }
}
