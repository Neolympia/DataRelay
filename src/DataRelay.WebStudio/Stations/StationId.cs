using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DataRelay.WebStudio.Stations;

// A station file's name without its extension, which is how the API and the
// page refer to a file whatever station it holds, broken ones included. It
// becomes a file name, so it is held to what is safe on every system the
// product installs on: no separators, no leading dot, none of the names
// Windows reserves for devices.
public static partial class StationId
{
    public const int MaxLength = 100;

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    public static bool IsValid(string? id)
    {
        return id is { Length: > 0 and <= MaxLength }
            && Shape().IsMatch(id)
            && !id.EndsWith('.')
            && !Reserved.Contains(id.Split('.')[0]);
    }

    public static string FileName(string id) => id + Engine.Secrets.DataSeal.Extension;

    // The file name for a new station, from the name people gave it: letters
    // and digits stay, accents lose their marks, anything else becomes a
    // dash, and a number follows when the name is taken. A name with nothing
    // usable left - written in another script, or a Windows device name -
    // falls back to "station".
    public static string From(string name, IEnumerable<string> taken)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(taken);

        var builder = new StringBuilder();
        foreach (char c in name.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(char.IsAsciiLetterOrDigit(c) || c == '_' ? char.ToLowerInvariant(c) : '-');
            }
        }

        // Room is left for the number that may follow.
        string stem = Dashes().Replace(builder.ToString(), "-").Trim('-');
        stem = stem.Length > MaxLength - 4 ? stem[..(MaxLength - 4)].TrimEnd('-') : stem;
        stem = IsValid(stem) ? stem : "station";

        HashSet<string> used = new(taken, StringComparer.OrdinalIgnoreCase);
        string id = stem;
        for (int number = 2; used.Contains(id); number++)
        {
            id = $"{stem}-{number}";
        }

        return id;
    }

    public static string Of(string file) => Path.GetFileNameWithoutExtension(file);

    [GeneratedRegex(@"^[A-Za-z0-9_][A-Za-z0-9_.-]*\z")]
    private static partial Regex Shape();

    [GeneratedRegex("-{2,}")]
    private static partial Regex Dashes();
}
