namespace DataRelay.Engine.Logs;

// A text with each alias followed by its value, and the aliases told back,
// each once and in order.
public sealed record LogTranslation(string Text, IReadOnlyList<string> ToldBack);
