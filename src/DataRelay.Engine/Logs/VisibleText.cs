using System.Globalization;
using System.Text;

namespace DataRelay.Engine.Logs;

// Text somebody else wrote, on its way to a terminal or a log: a name, a
// certificate's subject, a driver's message. A character that is not seen but
// acts there (one that moves the cursor, starts a line, turns the reading
// order round, or has no width) is written as its code, so the text can
// neither hide a line nor make one up.
public static class VisibleText
{
    // One value inside a line: a line's end in it is written as a code too.
    public static string Of(string text) => Shown(text, keepsLines: false);

    // Text that is made of lines: their ends, and tabs, stay.
    public static string Lines(string text) => Shown(text, keepsLines: true);

    private static string Shown(string text, bool keepsLines)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!text.EnumerateRunes().Any(rune => IsHidden(rune, keepsLines)))
        {
            return text;
        }

        var shown = new StringBuilder(text.Length + 16);
        foreach (Rune rune in text.EnumerateRunes())
        {
            if (!IsHidden(rune, keepsLines))
            {
                shown.Append(rune);
                continue;
            }

            shown.Append(rune.Value switch
            {
                '\n' => "\\n",
                '\r' => "\\r",
                '\t' => "\\t",
                > char.MaxValue => string.Create(CultureInfo.InvariantCulture, $"\\U{rune.Value:X8}"),
                _ => string.Create(CultureInfo.InvariantCulture, $"\\u{rune.Value:X4}")
            });
        }

        return shown.ToString();
    }

    private static bool IsHidden(Rune rune, bool keepsLines) =>
        Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
        && !(keepsLines && (rune.Value is '\n' or '\r' or '\t'));
}
