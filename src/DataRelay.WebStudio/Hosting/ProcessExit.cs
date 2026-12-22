using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Hosting;

// Every way out of the process once its start has begun: a refusal said where
// it can be read, a fault nothing foresaw logged rather than lost, and under
// the Windows service the exit code told to the service manager, which would
// otherwise read a process that died as a crash with no reason in the event
// log.
public sealed class ProcessExit
{
    private readonly ILogger _report;
    private readonly TextWriter? _refusals;

    private ProcessExit(ILogger report, TextWriter? refusals, ServiceOwner? owner)
    {
        _report = report;
        _refusals = refusals;
        Owner = owner;
    }

    // Set under the Windows service: every host the start runs follows its
    // stop, and none answers the service manager itself.
    public ServiceOwner? Owner { get; }

    // Runs the start and returns the process's exit code.
    public static async Task<int> RunAsync(ILogger report, Where where, Func<ProcessExit, Task<int>> start)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(where);
        ArgumentNullException.ThrowIfNull(start);
        ServiceOwner? owner = null;
        int exitCode;
        try
        {
            if (where is Where.UnderWindowsService && OperatingSystem.IsWindows())
            {
#pragma warning disable CA2000 // FinishAsync stops and disposes it, whatever the start did
                owner = await ServiceOwner.StartAsync();
#pragma warning restore CA2000
            }

            exitCode = await start(new ProcessExit(report, (where as Where.AtConsole)?.Refusals, owner));
        }

        // The service shows as running from the start, so it can be stopped
        // before a host has run: that host then refuses to start, and the stop
        // somebody asked for ends cleanly rather than as a fault to restart.
        catch (OperationCanceledException) when (owner?.StopAsked == true)
        {
            exitCode = ExitCode.Done;
        }
#pragma warning disable CA1031 // the last place a fault can be said before the process ends
        catch (Exception exception)
#pragma warning restore CA1031
        {
            StartupReport.WriteFault(report, exception);
            exitCode = ExitCode.Fault;
        }

        return await FinishAsync(owner, exitCode, report);
    }

    public int Refuse(string? reason)
    {
        if (_refusals is null)
        {
            StartupReport.WriteRefusal(_report, reason ?? string.Empty);
        }
        else
        {
            _refusals.WriteLine(reason);
        }

        return ExitCode.Refused;
    }

    private static async Task<int> FinishAsync(ServiceOwner? owner, int exitCode, ILogger report)
    {
        if (owner is null)
        {
            return exitCode;
        }

        try
        {
            await owner.StopAsync(exitCode);
            return exitCode;
        }
#pragma warning disable CA1031 // as above: nothing after this could say it
        catch (Exception exception)
#pragma warning restore CA1031
        {
            StartupReport.WriteFault(report, exception);
            return ExitCode.Fault;
        }
        finally
        {
            owner.Dispose();
        }
    }

    // Where the process runs, which decides where a refusal is said: at a
    // console it is written there; a service has none, and the report says
    // it, under the Windows service with a ServiceOwner answering for the
    // whole process.
    public abstract record Where
    {
        private Where()
        {
        }

        public sealed record AtConsole(TextWriter Refusals) : Where;

        public sealed record UnderSystemd : Where;

        public sealed record UnderWindowsService : Where;
    }
}
