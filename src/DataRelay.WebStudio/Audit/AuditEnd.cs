using System.Text.Json;
using DataRelay.Engine.Secrets;

namespace DataRelay.WebStudio.Audit;

// The last entry the log holds, sealed in a file of its own beside the
// months: its lines alone cannot say that newer ones were cut off after
// them. Written after the entry, so it may stay one behind, never ahead: a
// log ending before it has lost entries. File is the month the entry is in.
internal sealed record AuditEnd(long Sequence, string Hash, string File)
{
    private const string Name = "end";

    // Null when it is not there or does not open: who can write in the
    // folder can take it away, so the log notes when that is found.
    public static AuditEnd? Read(string directory, DataSeal seal)
    {
        try
        {
            return FolderIn(directory, seal).Open(Name).Value is { } content
                && JsonSerializer.Deserialize<AuditEnd>(content, AuditFormat.Json) is { Hash: not null, File: not null } end
                ? end
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // A failure is no reason to refuse the change, whose entry is written
    // already: the end stays behind until the next entry.
    public void SaveIfPossible(string directory, DataSeal seal)
    {
        try
        {
            FolderIn(directory, seal).Write(Name, JsonSerializer.SerializeToUtf8Bytes(this, AuditFormat.Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Behind, as after a crash.
        }
    }

    public static string FileIn(string directory) => Path.Combine(directory, Name + DataSeal.Extension);

    private static SealedFolder FolderIn(string directory, DataSeal seal) => new(directory, "audit", seal);
}
