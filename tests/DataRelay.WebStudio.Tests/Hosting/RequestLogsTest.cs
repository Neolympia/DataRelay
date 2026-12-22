using DataRelay.WebStudio.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

public sealed class RequestLogsTest
{
    // A request's path, and its query, reach no entry the studio logs while
    // serving it, neither in the message nor in a scope, while the request's
    // id still ties those entries together; tried with a credential's name
    // and a station's percent-encoded name the aliases do not know, against
    // the studio as it runs. The path names what the plant calls its
    // credentials, stations and accounts, and the Windows event log writes
    // every entry's scopes beside it, in the clear.
    [Fact]
    public async Task ARequestsPath_ReachesNoEntry()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        using var captured = new CapturingProvider();
        host.Service<ILoggerFactory>().AddProvider(captured);
        using HttpClient client = host.NewClient();

        using (await client.PutAsync(new Uri("/api/credentials/SecretPlantDb", UriKind.Relative), null, TestContext.Current.CancellationToken))
        using (await client.PostAsync(new Uri("/api/online/Linea%20Nord/take-offline?note=Fornace", UriKind.Relative), null, TestContext.Current.CancellationToken))
        {
        }

        Assert.Contains(captured.Lines, line => line.Contains("RequestId:", StringComparison.Ordinal));
        foreach (string name in new[] { "SecretPlantDb", "Linea", "Fornace" })
        {
            Assert.DoesNotContain(captured.Lines, line => line.Contains(name, StringComparison.OrdinalIgnoreCase));
        }
    }

    // ASP.NET's categories never log below Information, and its request
    // lines not below Warning, even with the configuration at Trace for
    // them and for everything; DataRelay's own categories keep Trace.
    // Below those levels routing, static files and the server write the
    // request's path in line after line, and turning a log to Debug to look
    // into a fault would put every name it carries into the process logs.
    [Fact]
    public void AspNetCoresLines_HoldTheirFloors_WhateverTheConfiguration()
    {
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Logging:LogLevel:Default"] = "Trace",
            ["Logging:LogLevel:Microsoft.AspNetCore"] = "Trace",
            ["Logging:LogLevel:Microsoft.AspNetCore.Hosting.Diagnostics"] = "Trace",
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging(logging => logging.AddConfiguration(configuration.GetSection("Logging")).SetMinimumLevel(LogLevel.Trace).AddProvider(new CapturingProvider()));
        services.AddRequestLogs();
        using ServiceProvider provider = services.BuildServiceProvider();
        ILoggerFactory factory = provider.GetRequiredService<ILoggerFactory>();

        Assert.False(factory.CreateLogger("Microsoft.AspNetCore.Routing.Matching.DfaMatcher").IsEnabled(LogLevel.Debug));
        Assert.True(factory.CreateLogger("Microsoft.AspNetCore.Routing.Matching.DfaMatcher").IsEnabled(LogLevel.Information));
        Assert.False(factory.CreateLogger("Microsoft.AspNetCore.Hosting.Diagnostics").IsEnabled(LogLevel.Information));
        Assert.True(factory.CreateLogger("Microsoft.AspNetCore.Hosting.Diagnostics").IsEnabled(LogLevel.Warning));
        Assert.True(factory.CreateLogger("DataRelay.Stations").IsEnabled(LogLevel.Trace));
    }

    // Every entry it is handed, as a line of its message and its scopes, as
    // a provider that writes scopes does.
    private sealed class CapturingProvider : ILoggerProvider, ILogger, ISupportExternalScope
    {
        private readonly Lock _gate = new();
        private readonly List<string> _lines = [];
        private IExternalScopeProvider? _scopes;

        public IReadOnlyList<string> Lines
        {
            get
            {
                lock (_gate)
                {
                    return [.. _lines];
                }
            }
        }

        public ILogger CreateLogger(string categoryName) => this;

        public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;

        void ILogger.Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var line = new System.Text.StringBuilder(formatter(state, exception));
            _scopes?.ForEachScope((scope, text) => text.Append(" => ").Append(scope), line);
            lock (_gate)
            {
                _lines.Add(line.ToString());
            }
        }

        bool ILogger.IsEnabled(LogLevel logLevel) => true;

        IDisposable? ILogger.BeginScope<TState>(TState state) => _scopes?.Push(state);

        public void Dispose()
        {
        }
    }
}
