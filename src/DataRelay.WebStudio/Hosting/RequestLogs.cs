using DataRelay.Engine.Logs;

namespace DataRelay.WebStudio.Hosting;

// A request's path never reaches a log: it names a credential, a station or
// an account (PUT /api/credentials/{name}) the aliases may not know yet, or
// percent-encoded as they would not find it.
// - ASP.NET's request lines are kept out by a floor, the request's id in
//   the entries written within it being what ties them together.
// - Below Information, ASP.NET's categories write the path in many more
//   lines (routing, static files, the server), so they stay at Information
//   whatever the configuration asks.
// - The scope the host opens around a request carries the path beside its
//   id, written by every provider that writes scopes (the Windows event log
//   always does), whatever the level: it goes on with the id alone.
// It wraps the logger factory outside the aliases and only takes away.
public static class RequestLogs
{
    private const string AspNetCore = "Microsoft.AspNetCore";
    private const string Hosting = "Microsoft.AspNetCore.Hosting.Diagnostics";
    private const string RequestPath = "RequestPath";

    public static IServiceCollection AddRequestLogs(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddLogFloor(AspNetCore, LogLevel.Information);
        services.AddLogFloor(Hosting, LogLevel.Warning);
        return services.WrapLoggerFactory((_, inner) => new Factory(inner));
    }

    private sealed class Factory(ILoggerFactory inner) : ILoggerFactory
    {
        public ILogger CreateLogger(string categoryName)
        {
            ILogger logger = inner.CreateLogger(categoryName);
            return categoryName == Hosting ? new Logger(logger) : logger;
        }

        public void AddProvider(ILoggerProvider provider) => inner.AddProvider(provider);

        // The factory wrapped is the container's to dispose.
        public void Dispose()
        {
        }
    }

    private sealed class Logger(ILogger inner) : ForwardingLogger(inner)
    {
        public override IDisposable? BeginScope<TState>(TState state) =>
            state is IReadOnlyList<KeyValuePair<string, object?>> pairs && pairs.Any(pair => pair.Key == RequestPath)
                ? Inner.BeginScope(new Scope([.. pairs.Where(pair => pair.Key != RequestPath)]))
                : Inner.BeginScope(state);

        public override void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Inner.Log(logLevel, eventId, state, exception, formatter);
    }

    private sealed class Scope(KeyValuePair<string, object?>[] pairs) : List<KeyValuePair<string, object?>>(pairs)
    {
        public override string ToString() => string.Join(' ', this.Select(pair => $"{pair.Key}:{pair.Value}"));
    }
}
