using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json.Serialization;

namespace DataRelay.WebStudio.Audit;

// Where a page of the log stops: the file its oldest entry is in and the
// byte that entry's line starts at. The page after it holds what lies before
// that byte in that file and in every file sorting before it, so it starts
// reading there rather than from the newest entry again. Written as
// "name:offset"; the name is only ever compared with the names of the log's
// own files, never made into a path, so a cursor written by hand can only
// point nowhere.
[JsonConverter(typeof(AuditCursorJsonConverter))]
public sealed record AuditCursor(string File, long Offset)
{
    // How far a file is read for the page after this cursor: all of a file
    // that sorts before it, up to the offset in its own file, and nothing of
    // a newer one (null).
    public long? EndIn(string fileName) => string.CompareOrdinal(fileName, File) switch
    {
        < 0 => long.MaxValue,
        0 => Offset,
        _ => null,
    };

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{File}:{Offset}");

    // The form the query string and the assistant's tools hand back: a name,
    // a colon and a byte offset that is not negative.
    public static bool TryParse(string? value, [NotNullWhen(true)] out AuditCursor? cursor)
    {
        cursor = null;
        int colon = value?.LastIndexOf(':') ?? -1;
        if (colon <= 0 || !long.TryParse(value.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out long offset))
        {
            return false;
        }

        cursor = new AuditCursor(value![..colon], offset);
        return true;
    }
}
