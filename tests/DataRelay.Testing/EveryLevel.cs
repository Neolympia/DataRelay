using Microsoft.Extensions.Logging;

namespace DataRelay.Testing;

// A provider whose loggers would write every level and write nothing, so
// only the filters decide what IsEnabled answers; named EveryLevel for a
// configuration that sets a level for one provider.
[ProviderAlias("EveryLevel")]
public sealed class EveryLevel : ILoggerProvider, ILogger
{
    public ILogger CreateLogger(string categoryName) => this;

    public void Dispose()
    {
    }

    void ILogger.Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
    }

    bool ILogger.IsEnabled(LogLevel logLevel) => true;

    IDisposable? ILogger.BeginScope<TState>(TState state) => null;
}
