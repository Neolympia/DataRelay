using Microsoft.Extensions.Logging;

namespace DataRelay.Engine.Logs;

// The logging factory behind the aliases: every logger it hands out hides
// what it is given before the factory's own logger passes it, filtered as
// always, to each provider. The container disposes the inner factory.
internal sealed class AliasingLoggerFactory(ILoggerFactory inner, LogAliases aliases) : ILoggerFactory
{
    public ILogger CreateLogger(string categoryName) => new AliasingLogger(inner.CreateLogger(categoryName), aliases, LogAliases.IsOwn(categoryName));

    public void AddProvider(ILoggerProvider provider) => inner.AddProvider(provider);

    public void Dispose()
    {
    }
}
