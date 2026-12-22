using System.Text.Json;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.KeyCopy;

// When the last key copy was made and the name of the key it holds
// (DataSeal.IdOf), so the page can say when a copy no longer holds the key in
// use: after starting over, or a key put back from a copy of another. A copy
// put back here counts as made here, since whoever put it back holds that
// very file.
public sealed class LastKeyCopy(string path)
{
    private static readonly JsonSerializerOptions Format = new() { WriteIndented = true };

    // Beside the data folder's other records, outside every snapshot: a
    // snapshot restored would otherwise say a copy was made that was not.
    public static LastKeyCopy In(string dataDirectory) => new(Path.Combine(dataDirectory, "key-copy", "last-copy.json"));

    // A file that cannot be read is taken as no copy: the page then asks for
    // one, which is the safe mistake.
    public Copy? Read()
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<Copy>(File.ReadAllBytes(path), Format) : null;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // A record that will not go only has the page ask for a copy again, which
    // is no reason to fail one already made.
    public void Remember(DateTimeOffset at, string dataKey)
    {
        try
        {
            PrivateFile.Replace(path, stream => JsonSerializer.Serialize(stream, new Copy(at, dataKey), Format));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    public sealed record Copy(DateTimeOffset At, string? DataKey);
}
