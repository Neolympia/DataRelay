using System.Text;
using System.Text.RegularExpressions;

namespace DataRelay.Controllers.Siemens;

// How a station writes a tag of a Siemens PLC: its names joined by dots, as
// TIA Portal writes them, Line.Trigger, MyTag or Types.Lines[2].Speed. A name
// that is not a plain identifier keeps its quotes: "My DB"."a.b". Quotes
// around a plain name are also read, so TIA Portal's "Line".Trigger and the
// server's "Line"."Trigger" name the same tag. The engine carries the one
// spelling Canonical gives; the S7-1500's server names its node with every
// name in quotes, which only its bridge needs (NodeName).
public static partial class SiemensAddress
{
    // The address as the engine carries it, or null when the text is not a
    // Siemens tag.
    public static string? Canonical(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        return Parts(Written(), text) is { } parts ? Join(parts, quoteAll: false) : null;
    }

    // The name the S7-1500's server gives the node of an address the engine
    // carries: every name in quotes.
    public static string NodeName(string address)
    {
        ArgumentNullException.ThrowIfNull(address);

        return Parts(Written(), address) is { } parts
            ? Join(parts, quoteAll: true)
            : throw new ArgumentException($"'{address}' is not a Siemens address.", nameof(address));
    }

    // The address of a node the server names, or null when the name is not in
    // the server's form: a node of its own tree, such as DataBlocksGlobal,
    // which no station names.
    public static string? OfNodeName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return Parts(Served(), name) is { } parts ? Join(parts, quoteAll: false) : null;
    }

    private static List<Part>? Parts(Regex form, string text)
    {
        Match match = form.Match(text);
        if (!match.Success)
        {
            return null;
        }

        return [.. match.Groups["part"].Captures.Select(capture => capture.Value.TrimStart('.') switch
        {
            ['[', ..] index => new Part(index, IsIndex: true),
            ['"', .. var name, '"'] => new Part(name, IsIndex: false),
            var name => new Part(name, IsIndex: false),
        })];
    }

    private static string Join(List<Part> parts, bool quoteAll)
    {
        var text = new StringBuilder();
        foreach (Part part in parts)
        {
            if (part.IsIndex)
            {
                text.Append(part.Text);
                continue;
            }

            if (text.Length > 0)
            {
                text.Append('.');
            }

            text.Append(quoteAll || !Plain().IsMatch(part.Text) ? $"\"{part.Text}\"" : part.Text);
        }

        return text.ToString();
    }

    private readonly record struct Part(string Text, bool IsIndex);

    // A name written without quotes: a letter or an underscore, then letters,
    // digits and underscores, as an identifier in TIA Portal's SCL. The page's
    // import from TIA Portal's files writes names by the same rule.
    [GeneratedRegex("""\A[\p{L}_][\p{L}\p{Nd}_]*\z""")]
    private static partial Regex Plain();

    [GeneratedRegex("""\A(?<part>"[^"]+"|[\p{L}_][\p{L}\p{Nd}_]*)(?<part>\."[^"]+"|\.[\p{L}_][\p{L}\p{Nd}_]*|\[\d+(?:,\d+)*\])*\z""")]
    private static partial Regex Written();

    [GeneratedRegex("""\A(?<part>"[^"]+")(?<part>\."[^"]+"|\[\d+(?:,\d+)*\])*\z""")]
    private static partial Regex Served();
}
