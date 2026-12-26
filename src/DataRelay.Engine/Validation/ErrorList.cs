using System.Collections;

namespace DataRelay.Engine.Validation;

// What a check finds as it goes through a station, errors or warnings. It
// keeps the first ones, with their texts cut to a length anybody reads, then
// says that there are more: a file full of mistakes, or one long name every
// message repeats, would otherwise come back many times larger than it is,
// at every look at the stations. Total goes on counting, so whoever compares
// it before and after a part still learns whether that part is sound.
public sealed class ErrorList : IEnumerable<ConfigurationError>
{
    public const int Most = 100;
    public const int LongestText = 500;

    private readonly List<ConfigurationError> _first = [];

    public int Total { get; private set; }

    public bool Full => Total > Most;

    public void Add(ConfigurationError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        Total++;
        if (_first.Count < Most)
        {
            _first.Add(new ConfigurationError(
                Short(error.Path),
                error.Code,
                Short(error.Message),
                error.Values?.ToDictionary(pair => pair.Key, pair => pair.Value is string text ? Short(text) : pair.Value)));
        }
    }

    public void AddRange(IEnumerable<ConfigurationError> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        foreach (ConfigurationError error in errors)
        {
            Add(error);
        }
    }

    public IEnumerator<ConfigurationError> GetEnumerator() => (Full ? _first.Append(More) : _first).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private static ConfigurationError More { get; } = new(
        "$",
        FieldCodes.MoreProblems,
        $"Only the first {Most} problems are listed: the others show once these are corrected.",
        new Dictionary<string, object> { ["max"] = Most });

    // Never between the two halves of one character, which JSON refuses.
    private static string Short(string text)
    {
        if (text.Length <= LongestText)
        {
            return text;
        }

        int end = char.IsHighSurrogate(text[LongestText - 1]) ? LongestText - 1 : LongestText;
        return $"{text[..end]}…";
    }
}
