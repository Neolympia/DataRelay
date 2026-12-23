using System.Globalization;
using System.Text.Json;
using DataRelay.Engine.Secrets;

namespace DataRelay.WebStudio.Stations;

// Every version of every station, one sealed file each, named by the
// station's id and the version's number. They stand beside the audit log and
// are kept as it is: a deleted station leaves its own, no snapshot takes them,
// and a restore does not take them back in time.
public sealed class VersionFolder(string dataDirectory, DataSeal seal)
{
    // A file that opens but lacks a part is unreadable, not a version with
    // a gap somebody would then apply.
    private static readonly JsonSerializerOptions Format = new()
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };

    private readonly SealedFolder _files = SealedIn(dataDirectory, seal);

    public static string DirectoryIn(string dataDirectory) => Path.Combine(dataDirectory, "versions");

    public static SealedFolder SealedIn(string dataDirectory, DataSeal seal) => new(DirectoryIn(dataDirectory), "station version", seal);

    public static string FileName(string id, int number) => NameOf(id, number) + DataSeal.Extension;

    // Above every number given, those of files that will not open included,
    // so no version is ever written over.
    public int NextOf(string id) => FilesOf(id).Select(file => file.Number).DefaultIfEmpty().Max() + 1;

    // The newest first, with null for one that will not open.
    public IReadOnlyList<(int Number, StationVersion? Version)> AllOf(string id) =>
        [.. FilesOf(id).OrderByDescending(file => file.Number).Select(file => (file.Number, Open(file.Name).Version))];

    // The newest made from the station's saved file, rather than from another
    // version: the file as it was last applied.
    public StationVersion? LastApplied(string id) =>
        FilesOf(id).OrderByDescending(file => file.Number).Select(file => Open(file.Name).Version).FirstOrDefault(version => version is { Origin.From: null });

    public (SealedState State, StationVersion? Version) Open(string id, int number) =>
        FilesOf(id).Where(file => file.Number == number).Select(file => file.Name).FirstOrDefault() is { } name
            ? Open(name)
            : (SealedState.Absent, null);

    public void Write(string id, int number, StationVersion version) =>
        _files.Write(NameOf(id, number), JsonSerializer.SerializeToUtf8Bytes(version, Format));

    // Takes back a version that did not get to run after all. A disk that
    // refuses that too leaves it: the failure that stopped it is the one to
    // report, and the audit log says the change failed.
    public void Withdraw(string id, int number)
    {
        try
        {
            _files.Delete(NameOf(id, number));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private (SealedState State, StationVersion? Version) Open(string name)
    {
        (SealedState state, byte[]? value) = _files.Open(name);
        if (value is null)
        {
            return (state, null);
        }

        try
        {
            return JsonSerializer.Deserialize<StationVersion>(value, Format) is { } version ? (state, version) : (SealedState.Unreadable, null);
        }
        catch (JsonException)
        {
            return (SealedState.Unreadable, null);
        }
    }

    // An id may hold dots, so the number is what follows the last one. Case
    // does not tell ids apart, though it may tell files.
    private IEnumerable<(int Number, string Name)> FilesOf(string id)
    {
        foreach (string name in _files.Names())
        {
            int dot = name.LastIndexOf('.');
            if (dot > 0
                && name.AsSpan(0, dot).Equals(id, StringComparison.OrdinalIgnoreCase)
                && int.TryParse(name.AsSpan(dot + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int number))
            {
                yield return (number, name);
            }
        }
    }

    private static string NameOf(string id, int number) => string.Create(CultureInfo.InvariantCulture, $"{id}.{number}");
}
