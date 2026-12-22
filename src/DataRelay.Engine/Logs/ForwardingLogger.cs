using Microsoft.Extensions.Logging;

namespace DataRelay.Engine.Logs;

// A logger that hands everything on to another, for a wrapper of the logger
// factory to change only what it is about: the entries, and the scopes if it
// must.
public abstract class ForwardingLogger(ILogger inner) : ILogger
{
    protected ILogger Inner { get; } = inner;

    public virtual IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => Inner.BeginScope(state);

    public bool IsEnabled(LogLevel logLevel) => Inner.IsEnabled(logLevel);

    public abstract void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter);
}
