using Microsoft.Extensions.Logging;

namespace DataRelay.Engine.SmokeTests;

// Hands the same logger to every category, for code that makes its own
// loggers from a factory.
internal sealed class OneLoggerFactory(ILogger logger) : ILoggerFactory
{
    public ILogger CreateLogger(string categoryName) => logger;

    public void AddProvider(ILoggerProvider provider)
    {
    }

    public void Dispose()
    {
    }
}
