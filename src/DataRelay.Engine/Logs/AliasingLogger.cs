using Microsoft.Extensions.Logging;

namespace DataRelay.Engine.Logs;

// Hands the factory's logger every entry and scope with its values hidden,
// once the aliases have begun; until then, as it came. A scope is hidden when
// it begins, so every provider that reads it later reads it hidden. Only
// DataRelay's own categories name their fields as the aliases read them
// (LogAliases.IsOwn).
internal sealed class AliasingLogger(ILogger inner, LogAliases aliases, bool own) : ForwardingLogger(inner)
{
    public override IDisposable? BeginScope<TState>(TState state) =>
        aliases.Active ? Inner.BeginScope(HiddenState.OfScope(state, aliases, own)) : Inner.BeginScope(state);

    public override void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);
        if (!aliases.Active)
        {
            Inner.Log(logLevel, eventId, state, exception, formatter);
            return;
        }

        if (Inner.IsEnabled(logLevel))
        {
            Inner.Log(logLevel, eventId, HiddenState.Of(state, exception, formatter, aliases, own), null, HiddenState.Format);
        }
    }
}
