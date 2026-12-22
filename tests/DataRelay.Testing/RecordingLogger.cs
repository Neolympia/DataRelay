using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace DataRelay.Testing;

// Keeps the event ids and the text of everything logged, for the few
// behaviours whose only outward sign is what the log says.
public sealed class RecordingLogger : ILogger
{
    private readonly ConcurrentQueue<int> _events = new();
    private readonly ConcurrentQueue<string> _messages = new();

    public IReadOnlyList<int> Events => [.. _events];

    public IReadOnlyList<string> Messages => [.. _messages];

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        _events.Enqueue(eventId.Id);
        _messages.Enqueue(formatter(state, exception));
    }
}
