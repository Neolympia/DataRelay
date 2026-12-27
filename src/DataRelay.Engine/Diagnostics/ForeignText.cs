namespace DataRelay.Engine.Diagnostics;

// A text that comes from outside, the plant's or a server's, in a message
// that goes to the PLC, the log and the page: told by its start alone, since
// whoever wrote it chose how long it is.
public static class ForeignText
{
    // A value beside others in one sentence.
    private const int LongestValue = 80;

    // Never cut inside a character of two UTF-16 units, which JSON refuses.
    public static string Abridged(string text, int longest = LongestValue)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (text.Length <= longest)
        {
            return text;
        }

        int cut = char.IsHighSurrogate(text[longest - 1]) ? longest - 1 : longest;
        return $"{text[..cut]}...";
    }
}
