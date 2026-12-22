using System.Collections;
using System.Globalization;
using System.Text;

namespace DataRelay.Engine.Logs;

// A log message composed again from its template, each value through the
// caller's own text: the template's words are left alone, so a station named
// like one of them hides only the value, never the sentence around it.
internal static class LogTemplate
{
    public const string FormatKey = "{OriginalFormat}";

    // Null when the template is malformed or names a value it was not given:
    // the caller then works on the text the logger composed itself.
    public static string? Render(string template, IReadOnlyList<KeyValuePair<string, object?>> values, Func<string, object?, string?, string> text)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(text);

        var rendered = new StringBuilder(template.Length + 32);
        int at = 0;
        while (at < template.Length)
        {
            char c = template[at];
            bool doubled = at + 1 < template.Length && template[at + 1] == c;
            if (c == '}' || (c == '{' && doubled))
            {
                rendered.Append(c);
                at += doubled ? 2 : 1;
                continue;
            }

            if (c != '{')
            {
                rendered.Append(c);
                at++;
                continue;
            }

            int close = template.IndexOf('}', at + 1);
            if (close < 0)
            {
                return null;
            }

            string hole = template[(at + 1)..close];
            int colon = hole.IndexOf(':', StringComparison.Ordinal);
            string? format = colon < 0 ? null : hole[(colon + 1)..];
            string named = colon < 0 ? hole : hole[..colon];
            int comma = named.IndexOf(',', StringComparison.Ordinal);
            int alignment = 0;
            if (comma >= 0 && !int.TryParse(named[(comma + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out alignment))
            {
                return null;
            }

            string name = (comma < 0 ? named : named[..comma]).Trim();
            if (!TryFind(values, name, out object? value))
            {
                return null;
            }

            string piece = text(name, value, format);
            rendered.Append(alignment >= 0 ? piece.PadLeft(alignment) : piece.PadRight(-alignment));
            at = close + 1;
        }

        return rendered.ToString();
    }

    // As the logging library writes a value: the invariant culture, whatever
    // the machine's, a list with commas, nothing as "(null)".
    public static string Plain(object? value, string? format) => value switch
    {
        null => "(null)",
        string text => text,
        IFormattable formattable => formattable.ToString(format, CultureInfo.InvariantCulture),
        IEnumerable items => string.Join(", ", items.Cast<object?>().Select(item => Plain(item, null))),
        _ => value.ToString() ?? string.Empty,
    };

    private static bool TryFind(IReadOnlyList<KeyValuePair<string, object?>> values, string name, out object? value)
    {
        foreach (KeyValuePair<string, object?> pair in values)
        {
            if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase))
            {
                value = pair.Value;
                return true;
            }
        }

        value = null;
        return false;
    }
}
