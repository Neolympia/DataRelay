using System.Collections;

namespace DataRelay.Engine.Logs;

// A log entry, or a scope, with every value it carries hidden: the message,
// the exception's text appended to it, and the values a provider may write
// one by one (EventSource does), so none of them reaches any provider in the
// clear. What is left of a value is made visible, since a name chosen by
// somebody else may carry a line's end, to make an entry up, or act on the
// terminal the log is read on.
internal sealed class HiddenState : IReadOnlyList<KeyValuePair<string, object?>>
{
    public static readonly Func<HiddenState, Exception?, string> Format = (state, _) => state.Message;

    private readonly KeyValuePair<string, object?>[] _values;

    private HiddenState(string message, KeyValuePair<string, object?>[] values)
    {
        Message = message;
        _values = values;
    }

    public string Message { get; }

    public int Count => _values.Length;

    public KeyValuePair<string, object?> this[int index] => _values[index];

    // The exception goes into the message, since a provider writes it apart
    // from the message and in the clear: its text carries the PLC's URL or the
    // database server's name more often than any field does.
    public static HiddenState Of<TState>(TState state, Exception? exception, Func<TState, Exception?, string> formatter, LogAliases aliases, bool own)
    {
        HiddenState entry = From(state as IReadOnlyList<KeyValuePair<string, object?>>, () => formatter(state, null), aliases, own);
        return exception is null ? entry : new HiddenState(entry.Message + Environment.NewLine + VisibleText.Lines(aliases.Hide(exception.ToString())), entry._values);
    }

    public static HiddenState OfScope(object state, LogAliases aliases, bool own)
    {
        ArgumentNullException.ThrowIfNull(state);
        return From(state as IReadOnlyList<KeyValuePair<string, object?>>, () => state.ToString() ?? string.Empty, aliases, own);
    }

    public IEnumerator<KeyValuePair<string, object?>> GetEnumerator() => ((IEnumerable<KeyValuePair<string, object?>>)_values).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public override string ToString() => Message;

    // The fields first, so the text of the entry or scope hides them too. A
    // state that is no list of values is hidden as free text.
    private static HiddenState From(IReadOnlyList<KeyValuePair<string, object?>>? state, Func<string> formatted, LogAliases aliases, bool own)
    {
        IReadOnlyList<KeyValuePair<string, object?>> values = state ?? [];
        KeyValuePair<string, object?>[] hidden = Hide(values, aliases, own);
        return new HiddenState(MessageOf(values, formatted, aliases, own), hidden);
    }

    // A sensitive field first becomes known, so the same value is hidden in
    // the free text of the same entry. Numbers, times and the like name
    // nothing and stay what they are.
    private static KeyValuePair<string, object?>[] Hide(IReadOnlyList<KeyValuePair<string, object?>> values, LogAliases aliases, bool own)
    {
        foreach (KeyValuePair<string, object?> pair in values)
        {
            if (NamesThePlant(pair.Key, pair.Value, own))
            {
                aliases.Meet(LogTemplate.Plain(pair.Value, null));
            }
        }

        return
        [
            .. values.Select(pair => pair.Key == LogTemplate.FormatKey || pair.Value is null or bool or Enum or TimeSpan or DateTime or DateTimeOffset || IsNumber(pair.Value)
                ? pair
                : new KeyValuePair<string, object?>(pair.Key, TextOf(pair.Key, pair.Value, null, aliases, own)))
        ];
    }

    // From the template when there is one, so its own words are never
    // replaced; otherwise the text as formatted, hidden as free text.
    private static string MessageOf(IReadOnlyList<KeyValuePair<string, object?>> values, Func<string> formatted, LogAliases aliases, bool own) =>
        (values.FirstOrDefault(pair => pair.Key == LogTemplate.FormatKey).Value is string template
            ? LogTemplate.Render(template, values, (name, value, format) => TextOf(name, value, format, aliases, own))
            : null)
        ?? VisibleText.Lines(aliases.Hide(formatted()));

    private static string TextOf(string name, object? value, string? format, LogAliases aliases, bool own)
    {
        string text = LogTemplate.Plain(value, format);
        return VisibleText.Of(NamesThePlant(name, value, own) ? aliases.HideField(text) : aliases.Hide(text));
    }

    // Only DataRelay's own categories name their fields as the aliases read
    // them (LogAliases.IsOwn).
    private static bool NamesThePlant(string field, object? value, bool own) =>
        own && value is not null && LogAliases.IsSensitive(field);

    private static bool IsNumber(object value) =>
        value is byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal;
}
