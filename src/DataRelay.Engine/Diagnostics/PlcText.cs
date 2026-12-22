using System.Text;

namespace DataRelay.Engine.Diagnostics;

// Text on its way to a text tag on the panel. A character past the last one
// the tag's type holds would reach the operator as noise, or not at all, so
// it becomes a question mark; control characters are taken out. Either way
// the result is a single line, because driver and database messages carry
// line breaks that panels render as blanks or boxes.
internal static class PlcText
{
    private const string TruncationMarker = "...";
    private const char Replacement = '?';

    internal static string ForTag(string text, char lastCharacter, int maxLength)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfNegative(maxLength);

        return Truncate(Flatten(text, lastCharacter), maxLength);
    }

    private static string Flatten(string text, char lastCharacter)
    {
        var flat = new StringBuilder(text.Length);
        bool separated = false;

        foreach (char c in text)
        {
            if (char.IsWhiteSpace(c))
            {
                separated = flat.Length > 0;
                continue;
            }

            if (char.IsControl(c))
            {
                continue;
            }

            if (separated)
            {
                flat.Append(' ');
                separated = false;
            }

            flat.Append(c > lastCharacter ? Replacement : c);
        }

        return flat.ToString();
    }

    // A cut string says so: an operator reading a sentence that stops mid-word
    // needs to know the rest is in the log and not on the panel.
    private static string Truncate(string text, int maxLength)
    {
        if (text.Length <= maxLength)
        {
            return text;
        }

        return maxLength <= TruncationMarker.Length
            ? Head(text, maxLength).TrimEnd()
            : string.Concat(Head(text, maxLength - TruncationMarker.Length).TrimEnd(), TruncationMarker);
    }

    // Never half of a character that takes two UTF-16 units.
    private static string Head(string text, int length)
    {
        return length > 0 && char.IsHighSurrogate(text[length - 1]) ? text[..(length - 1)] : text[..length];
    }
}
