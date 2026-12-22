using DataRelay.Engine.Logs;
using Microsoft.Extensions.Logging;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

public sealed partial class LogsBehindAliasesTest
{
    private const string Station = "Press4";

    // With the web, every logger the studio hands out hides a known name,
    // whichever provider writes it, one added after the start included;
    // tried with a station's name logged once the aliases began. A studio
    // whose host skipped the aliases would put every name in the journal.
    [Fact]
    public async Task WithTheWeb_EveryLoggerHidesAKnownName()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        LogAliases aliases = host.Service<LogAliases>();
        Assert.True(aliases.Begin(host.Seal, LogAliases.SealedIn(host.Data, host.Seal)));

        Assert.Equal($"Station {aliases.AliasOf(Station)} down", LoggedThrough(host.Service<ILoggerFactory>(), aliases));
    }

    private static string LoggedThrough(ILoggerFactory factory, LogAliases aliases)
    {
        aliases.Know(Station);
        using var captured = new CapturingProvider();
        factory.AddProvider(captured);
        Log.Down(factory.CreateLogger("DataRelay.Test"), Station);
        return Assert.Single(captured.Messages);
    }

    // Keeps the message of the test's own entry only: the host logs too.
    private sealed class CapturingProvider : ILoggerProvider, ILogger
    {
        public List<string> Messages { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;

        void ILogger.Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (eventId.Name == nameof(Log.Down))
            {
                Messages.Add(formatter(state, exception));
            }
        }

        bool ILogger.IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        IDisposable? ILogger.BeginScope<TState>(TState state) => null;

        public void Dispose()
        {
        }
    }

    private static partial class Log
    {
        [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "Station {Station} down")]
        public static partial void Down(ILogger logger, string station);
    }
}
