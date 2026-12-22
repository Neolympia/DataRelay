using DataRelay.Engine.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DataRelay.Engine.Runtime;

// The hosted service: hands the stations the process was started with to the
// supervisor, and stops them all when the host's token is cancelled, which is
// how systemd, the Windows Service Manager and Ctrl+C all reach us. Whatever
// changes the running set afterwards talks to the supervisor directly.
//
// Stopping waits for the runs in flight to answer their PLC, up to a
// deadline. A run lasts a minute at most, and the deadline leaves room for
// one superseded block on top of it while staying under the 90 seconds that
// systemd gives a service by default before it kills the process: whatever
// is still running by then gets cut off, and the log says so first.
public sealed partial class EngineService(
    IReadOnlyList<Station> stations,
    StationSupervisor supervisor,
    ILogger<EngineService> logger,
    TimeSpan? stopDeadline = null) : BackgroundService
{
    public static readonly TimeSpan DefaultStopDeadline = TimeSpan.FromSeconds(75);

    private readonly TimeSpan _stopDeadline = stopDeadline ?? DefaultStopDeadline;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        Log.Starting(logger, stations.Count);

        try
        {
            foreach (Station station in stations)
            {
                await supervisor.ApplyAsync(station, stoppingToken);
            }

            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host is shutting down, which is the only way out of here.
        }

        try
        {
            await supervisor.StopAllAsync().WaitAsync(_stopDeadline, CancellationToken.None);
            Log.Stopped(logger);
        }
        catch (TimeoutException)
        {
            Log.StoppedWithRunsInFlight(logger, _stopDeadline);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(5000, LogLevel.Information, "Engine starting with {Count} station(s).")]
        public static partial void Starting(ILogger logger, int count);

        [LoggerMessage(5001, LogLevel.Information, "Engine stopped.")]
        public static partial void Stopped(ILogger logger);

        [LoggerMessage(5002, LogLevel.Critical, "Engine stopped after waiting {Deadline} with runs still in flight; their PLCs get no answer.")]
        public static partial void StoppedWithRunsInFlight(ILogger logger, TimeSpan deadline);
    }
}
