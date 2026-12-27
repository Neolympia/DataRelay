using System.Text;
using System.Text.Json;
using DataRelay.Engine.Secrets;

namespace DataRelay.WebStudio.Audit;

// One reader's way through the log's files, remembering how far it got in
// each, so that following the log costs what was added and not the whole log
// again. It only reads up to a line's end: what follows may still be being
// written. Not safe for two callers at once; each reader has its own.
public sealed class AuditTail
{
    // Enough at once to keep a large log from being held whole in memory.
    private const int MostBytes = 1024 * 1024;

    private readonly string _directory;
    private readonly DataSeal _seal;
    private readonly Dictionary<string, long> _read = new(StringComparer.Ordinal);

    // A file read before is now shorter than what was read of it: lines were
    // taken out of a log that only grows.
    public bool Cut { get; private set; }

    internal AuditTail(string directory, DataSeal seal)
    {
        _directory = directory;
        _seal = seal;
    }

    // The next lines not yet handed out, opened, in the order they stand in
    // the files, or none when there are no more. A line that does not open or
    // has lost the shape of an entry is stepped over, as everywhere else in
    // the log; one that merely no longer matches its hash is handed out like
    // any other. With the key not opening nothing is handed out, and the same
    // lines come again once it does.
    public async Task<IReadOnlyList<AuditLogLine>> ReadAsync(CancellationToken ct)
    {
        try
        {
            foreach (string file in AuditFormat.Files(_directory))
            {
                while (await ReadWholeLinesAsync(file, ct) is ({ } text, long upTo))
                {
                    IReadOnlyList<string?> opened = AuditFormat.Open(_seal, file, text.Split('\n'));
                    _read[file] = upTo;
                    List<AuditLogLine> lines = [.. opened.Select(ToLine).OfType<AuditLogLine>()];
                    if (lines.Count > 0)
                    {
                        return lines;
                    }
                }
            }

            return [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new AuditUnavailableException("The audit log cannot be read.", ex);
        }
    }

    // The whole lines past what was handed out, and where they end; the
    // caller moves on to there only once they are opened.
    private async Task<(string Text, long UpTo)?> ReadWholeLinesAsync(string file, CancellationToken ct)
    {
        var options = new FileStreamOptions { Mode = FileMode.Open, Access = FileAccess.Read, Share = FileShare.ReadWrite };
        using var stream = new FileStream(file, options);

        long from = _read.GetValueOrDefault(file);
        long waiting = stream.Length - from;
        if (waiting <= 0)
        {
            Cut |= waiting < 0;
            return null;
        }

        stream.Seek(from, SeekOrigin.Begin);
        byte[] bytes = new byte[Math.Min(waiting, MostBytes)];
        await stream.ReadExactlyAsync(bytes, ct);
        int end = Array.LastIndexOf(bytes, (byte)'\n');

        // A single line longer than what is read at once is read on until its
        // end, and not with everything after it.
        while (end < 0 && bytes.Length < Math.Min(waiting, Array.MaxLength))
        {
            int held = bytes.Length;
            Array.Resize(ref bytes, (int)Math.Min(Math.Min(waiting, Array.MaxLength), held * 2L));
            await stream.ReadExactlyAsync(bytes.AsMemory(held), ct);
            end = Array.LastIndexOf(bytes, (byte)'\n');
        }

        if (end < 0)
        {
            return null;
        }

        return (Encoding.UTF8.GetString(bytes, 0, end), from + end + 1);
    }

    private static AuditLogLine? ToLine(string? text)
    {
        if (AuditFormat.Parse(text) is not { } line)
        {
            return null;
        }

        DateTimeOffset? time = line.Entry.TryGetProperty("time", out JsonElement value)
            && value.ValueKind == JsonValueKind.String
            && value.TryGetDateTimeOffset(out DateTimeOffset at) ? at : null;
        return new AuditLogLine(line.Sequence, line.Hash, time, text!);
    }
}

// A line as it was written, opened. Time is null when the line no longer has
// a readable one.
public sealed record AuditLogLine(long Sequence, string Hash, DateTimeOffset? Time, string Text);
