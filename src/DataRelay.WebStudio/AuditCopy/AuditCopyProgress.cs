using System.Text.Json;
using DataRelay.Engine.Secrets;

namespace DataRelay.WebStudio.AuditCopy;

// How far the copy to a server has got. Every mistake here is on the safe
// side: a file lost, damaged or about another server starts again from the
// first entry, and an entry sent twice is told apart by its sequence number.
public sealed class AuditCopyProgress(SealedFolder folder)
{
    public const string FileName = "progress";

    private static readonly JsonSerializerOptions Format = new() { WriteIndented = true };

    public Mark Read(AuditCopyTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);

        try
        {
            Saved? saved = folder.Open(FileName).Value is { } content ? JsonSerializer.Deserialize<Saved>(content, Format) : null;
            return saved is not null && saved.Destination == target.Destination && saved.Sequence >= 0 && (saved.Sequence == 0 || saved.Newest is { Hash: not null })
                ? new Mark(saved.Sequence, saved.Interrupted, saved.Newest)
                : new Mark(0, Interrupted: false, Newest: null);
        }
        catch (JsonException)
        {
            return new Mark(0, Interrupted: false, Newest: null);
        }
    }

    public void Save(AuditCopyTarget target, Mark mark)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(mark);

        var saved = new Saved(target.Destination, mark.Sequence, mark.Interrupted, mark.Newest);
        folder.Write(FileName, JsonSerializer.SerializeToUtf8Bytes(saved, Format));
    }

    // Sequence is the last entry taken for arrived: the copy goes on after it.
    // Interrupted says the log already holds the note that the copy stopped,
    // so the note is written once however many times DataRelay restarts during
    // one outage. Newest is the newest entry ever sent, which the log has to
    // hold still.
    public sealed record Mark(long Sequence, bool Interrupted, Sent? Newest);

    // An entry as the server was sent it. The hash tells it from another that
    // took its number.
    public sealed record Sent(long Sequence, string Hash);

    private sealed record Saved(string Destination, long Sequence, bool Interrupted, Sent? Newest);
}
