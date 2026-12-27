using System.Net;
using DataRelay.WebStudio.Access;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace DataRelay.WebStudio.Tests.Access;

public sealed class EncryptedFromOutsideTest
{
    // A refused request is written to the log once, however many follow: it
    // usually means a proxy in front of DataRelay serves plain HTTP, which
    // its owner must hear of, and a log filled with one line per request
    // would hide everything else. The line says from where, never the path
    // asked for: whoever sends the request writes it, line breaks included,
    // and it may name a station, a credential or an account in clear.
    [Fact]
    public async Task ARefusal_IsLoggedOnce()
    {
        var logger = new Recording();
        bool reached = false;
        var guard = new EncryptedFromOutside(_ => { reached = true; return Task.CompletedTask; }, logger);

        await guard.InvokeAsync(RemotePlainRequest());
        await guard.InvokeAsync(RemotePlainRequest());

        Assert.False(reached);
        (int id, string text) = Assert.Single(logger.Events);
        Assert.Equal(6101, id);
        Assert.Contains("192.168.1.50", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Press7", text, StringComparison.Ordinal);
    }

    private static DefaultHttpContext RemotePlainRequest()
    {
        var context = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider()
        };
        context.Request.Path = "/api/stations/Press7";
        context.Connection.RemoteIpAddress = IPAddress.Parse("192.168.1.50");
        context.Response.Body = new MemoryStream();
        return context;
    }

    private sealed class Recording : ILogger<EncryptedFromOutside>
    {
        private readonly List<(int Id, string Text)> _events = [];

        public IReadOnlyList<(int Id, string Text)> Events => _events;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            _events.Add((eventId.Id, formatter(state, exception)));
    }
}
