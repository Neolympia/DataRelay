using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using DataRelay.Engine.Secrets;

namespace DataRelay.WebStudio.Audit;

// One entry per line: {"entry":{...},"hash":"..."}, sealed under the data key
// and written as base64. The hash is taken over the entry's text exactly as it
// sat in the line, never over a copy serialized again at check time, so no
// change in how a later version formats JSON can make an untouched line look
// tampered with.
//
// A line is self-contained on purpose: one torn by a crash mid-write spoils
// only itself, and the next entry chains to the last whole one. Each is sealed
// for the month it belongs to, so a line moved into another file reads as
// damaged.
internal static class AuditFormat
{
    public const string FilePattern = "audit-*" + DataSeal.Extension;

    // What the first entry ever written points back to.
    public static readonly string Origin = new('0', 64);

    // Written to be read by people as well: the escaping that protects JSON
    // inside a web page only makes names and reasons harder to read here.
    // Control characters are still escaped, so an entry can never span lines.
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    // Throws InvalidOperationException when the key will not open, and
    // PlatformNotSupportedException when nothing on this system can keep one.
    public static string SealedLine(DataSeal seal, string file, AuditEntry entry, out string hash)
    {
        string text = JsonSerializer.Serialize(entry, Json);
        hash = HashOf(text);
        string line = $$"""{"entry":{{text}},"hash":"{{hash}}"}""";
        return Convert.ToBase64String(seal.Seal(Encoding.UTF8.GetBytes(line), PurposeOf(file))) + "\n";
    }

    public static string HashOf(string entryText) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(entryText)));

    // One file per month, named so that sorting the names sorts the months.
    public static string FileFor(string directory, DateTimeOffset time) =>
        Path.Combine(directory, $"audit-{time.UtcDateTime.ToString("yyyy-MM", CultureInfo.InvariantCulture)}{DataSeal.Extension}");

    public static IReadOnlyList<string> Files(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return [];
        }

        List<string> files = [.. Directory.GetFiles(directory, FilePattern)];
        files.Sort(StringComparer.Ordinal);
        return files;
    }

    // The month a file holds, from its name; null for a file this log did
    // not name.
    public static DateTimeOffset? MonthOf(string file)
    {
        string name = Path.GetFileNameWithoutExtension(file);
        return name.StartsWith("audit-", StringComparison.Ordinal)
            && DateTimeOffset.TryParseExact(name["audit-".Length..], "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset month)
            ? month
            : null;
    }

    // The log is read while it may be written to, so the file is opened
    // leaving others free to write; a line caught halfway is unreadable, like
    // a torn one, and simply skipped by whoever is reading.
    public static Task<IReadOnlyList<string?>> ReadLinesAsync(DataSeal seal, string file, CancellationToken ct) =>
        ReadLinesAsync(seal, file, upTo: null, ct);

    // The same, of the first upTo bytes alone when given: what was there when
    // their length was taken, whatever has been written since.
    public static async Task<IReadOnlyList<string?>> ReadLinesAsync(DataSeal seal, string file, long? upTo, CancellationToken ct)
    {
        Stream stream = OpenToRead(file);
        if (upTo is { } length)
        {
            Stream whole = stream;
            await using (whole)
            {
                byte[] start = new byte[Math.Min(length, whole.Length)];
                int read = await whole.ReadAtLeastAsync(start, start.Length, throwOnEndOfStream: false, ct);
                stream = new MemoryStream(start, 0, read);
            }
        }

        using var reader = new StreamReader(stream, Encoding.UTF8);
        List<string> lines = [];
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            lines.Add(line);
        }

        return Open(seal, file, lines);
    }

    public static FileStream OpenToRead(string file) =>
        new(file, new FileStreamOptions { Mode = FileMode.Open, Access = FileAccess.Read, Share = FileShare.ReadWrite });

    // Each line as written, in its place: a blank one stays blank, and one
    // that will not open, torn or altered, is null. Throws
    // AuditUnavailableException when no key opens, since every line would
    // then look damaged.
    public static IReadOnlyList<string?> Open(DataSeal seal, string file, IReadOnlyList<string> lines)
    {
        List<int> sealedAt = [];
        List<byte[]> contents = [];
        for (int index = 0; index < lines.Count; index++)
        {
            if (!string.IsNullOrWhiteSpace(lines[index]))
            {
                sealedAt.Add(index);
                contents.Add(FromBase64(lines[index]));
            }
        }

        string?[] opened = [.. lines.Select(line => string.IsNullOrWhiteSpace(line) ? line : null)];
        if (contents.Count == 0)
        {
            return opened;
        }

        byte[]?[] values = seal.UnsealEach(contents, PurposeOf(file))
            ?? throw new AuditUnavailableException("The data key will not open, so the audit log cannot be read.");
        for (int at = 0; at < values.Length; at++)
        {
            opened[sealedAt[at]] = values[at] is { } value ? Encoding.UTF8.GetString(value) : null;
        }

        return opened;
    }

    // Tied to the month in upper case, as every sealed file is to its name.
    private static string PurposeOf(string file) =>
        $"DataRelay audit {Path.GetFileNameWithoutExtension(file).ToUpperInvariant()}";

    // A line that is not base64 is damaged: empty content never opens.
    private static byte[] FromBase64(string line)
    {
        try
        {
            return Convert.FromBase64String(line);
        }
        catch (FormatException)
        {
            return [];
        }
    }

    public static AuditLine? Parse(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return null;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement entry = document.RootElement.GetProperty("entry");
            return new AuditLine(
                entry.Clone(),
                entry.GetRawText(),
                document.RootElement.GetProperty("hash").GetString() ?? string.Empty,
                entry.GetProperty("sequence").GetInt64(),
                entry.GetProperty("previous").GetString() ?? string.Empty);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }
}

// A line that has the shape of an entry. Whether it is the entry that was
// written is a separate question, answered by comparing Hash with the hash of
// EntryText.
internal sealed record AuditLine(JsonElement Entry, string EntryText, string Hash, long Sequence, string Previous)
{
    public bool IsIntact => AuditFormat.HashOf(EntryText) == Hash;

    // The entry as a reader is handed it, or null for a line that does not
    // read as one. A line rewritten under the key without what DataRelay
    // always writes (an actor and how they acted, the link to the entry
    // before, a change's field) is still shown, as altered, its missing parts
    // as absent: hidden, it would be an edit the auditor never sees.
    public AuditFound? ToFound()
    {
        AuditEntry? entry;
        try
        {
            entry = Entry.Deserialize<AuditEntry>(AuditFormat.Json);
        }
        catch (JsonException)
        {
            return null;
        }

        return entry is null ? null
            : entry is { Actor.Via: not null, Previous: not null } && entry.Changes?.All(change => change is { Field: not null }) != false ? new AuditFound(entry, IsIntact)
            : new AuditFound(WithGapsAbsent(entry), Intact: false);
    }

    // A null change says nothing and is left out; whoever acted, unknown, is
    // nobody's name and a way of acting the page shows as none.
    private static AuditEntry WithGapsAbsent(AuditEntry entry) => entry with
    {
        Actor = entry.Actor is { Via: not null } ? entry.Actor : new AuditActor(entry.Actor?.Name, AuditActor.Nobody, entry.Actor?.Address),
        Changes = entry.Changes?.Where(change => change is not null).Select(change => change.Field is null ? change with { Field = string.Empty } : change).ToList(),
        Previous = entry.Previous ?? string.Empty,
    };
}
