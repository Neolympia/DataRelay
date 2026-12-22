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
    // would hide everything else.
    [Fact]
    public async Task ARefusal_IsLoggedOnce()
    {
        var logger = new Recording();
        bool reached = false;
        var guard = new EncryptedFromOutside(_ => { reached = true; return Task.CompletedTask; }, logger);

        await guard.InvokeAsync(RemotePlainRequest());
        await guard.InvokeAsync(RemotePlainRequest());

        Assert.False(reached);
        Assert.Equal([6101], logger.Events);
    }

    private static DefaultHttpContext RemotePlainRequest()
    {
        var context = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider()
        };
        context.Connection.RemoteIpAddress = IPAddress.Parse("192.168.1.50");
        context.Response.Body = new MemoryStream();
        return context;
    }

    private sealed class Recording : ILogger<EncryptedFromOutside>
    {
        private readonly List<int> _events = [];

        public IReadOnlyList<int> Events => _events;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            _events.Add(eventId.Id);
    }
}
