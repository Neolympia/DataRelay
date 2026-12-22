using System.Diagnostics;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Observability;
using DataRelay.Engine.Runtime;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DataRelay.Engine.Tests.Runtime;

public sealed class EngineServiceTests
{
    // Shutdown waits for the runs in flight, but only so long: past the
    // deadline the service manager is about to kill the process, and the one
    // thing still worth doing is to leave a record of what gets cut off.
    [Fact]
    public async Task Stopping_PastTheDeadline_GivesUpWaitingAndSaysSo()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var plcs = new FakePlcSessionFactory();
        var executor = new FakeProcedureExecutor { Delay = TimeSpan.FromSeconds(10) };
        Station station = TestTransaction.CreateStation("Line1", TestTransaction.Create());
        await using var supervisor = new StationSupervisor(plcs, new FixedExecutors(executor), new EngineState([]), NullLoggerFactory.Instance);
        var log = new Recording();
        using var service = new EngineService([station], supervisor, log, stopDeadline: TimeSpan.FromMilliseconds(200));

        await service.StartAsync(ct);
        Assert.True(await plcs.Connected.WaitAsync(TimeSpan.FromSeconds(5), ct));
        FakePlcSession session = plcs.Sessions[0];
        await Eventually.TrueAsync(() => session.WatchCount == 1);
        session.Set(TestProgram.InputAddress, 5);
        session.Raise(TestProgram.TriggerAddress, (short)1);
        await executor.Started.WaitAsync(ct);

        var watch = Stopwatch.StartNew();
        await service.StopAsync(ct);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1.5), $"Stopping took {watch.Elapsed}.");
        Assert.Contains(5002, log.Inner.Events);
    }

    private sealed class Recording : ILogger<EngineService>
    {
        public RecordingLogger Inner { get; } = new();

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => Inner.BeginScope(state);

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Inner.Log(logLevel, eventId, state, exception, formatter);
    }
}
