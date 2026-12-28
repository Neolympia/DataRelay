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

    // Text that is made of lines: their ends, and tabs, stay. A carriage
    // return alone ends none: a terminal writes over the line it follows.
    public static string Lines(string text) => Shown(text, keepsLines: true);

    private static string Shown(string text, bool keepsLines)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!Runes(text, keepsLines).Any(each => each.IsHidden))
        {
            return text;
        }

        var shown = new StringBuilder(text.Length + 16);
        foreach ((Rune rune, bool isHidden) in Runes(text, keepsLines))
        {
            if (!isHidden)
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

    private static IEnumerable<(Rune Rune, bool IsHidden)> Runes(string text, bool keepsLines)
    {
        int next = 0;
        foreach (Rune rune in text.EnumerateRunes())
        {
            next += rune.Utf16SequenceLength;
            bool isKept = keepsLines && (rune.Value is '\n' or '\t' || (rune.Value == '\r' && next < text.Length && text[next] == '\n'));
            yield return (rune, ActsUnseen(rune) && !isKept);
        }
    }

    private static bool ActsUnseen(Rune rune) =>
        Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;
}
