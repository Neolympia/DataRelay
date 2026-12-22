using System.Text.Json;

namespace DataRelay.WebStudio.Snapshot;

// What a snapshot holds: the files of every part, when and where it was made.
// A class, not a record: a record prints its fields, and these are the
// installation's own files, private keys among them.
public sealed class SnapshotContent
{
    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web) { RespectNullableAnnotations = true };

    public required DateTimeOffset MadeAt { get; init; }

    public required string Computer { get; init; }

    public required IReadOnlyList<SnapshotEntry> Files { get; init; }

    public byte[] ToBytes() => JsonSerializer.SerializeToUtf8Bytes(this, Format);

    // Null for what is not such a content.
    public static SnapshotContent? From(byte[] bytes)
    {
        try
        {
            SnapshotContent? content = JsonSerializer.Deserialize<SnapshotContent>(bytes, Format);

            // The nullable annotations hold for the properties, not for a
            // list's items: a null file would be found only halfway through
            // putting the snapshot in place.
            return content?.Files.Any(file => file is null) == true ? null : content;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
