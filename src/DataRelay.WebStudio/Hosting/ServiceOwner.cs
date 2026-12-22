using System.Runtime.Versioning;
using System.ServiceProcess;
using DataRelay.Engine.Hosting;

namespace DataRelay.WebStudio.Hosting;

// The Windows service, answered for the whole process by a host of its own
// with nothing in it. One process may run several web hosts one after the
// other (the page that unlocks the data key, then the studio), and a host that
// answers the service manager tells it the service stopped when that host
// stops, so the studio after it could not answer again. So no host answers:
// each follows this one's stop instead, and this one tells the service manager
// the exit code once the process is done.
// Only StartAsync and PassOn are Windows-only: an owner exists nowhere else,
// so the rest is called without a platform check.
public sealed class ServiceOwner : IDisposable
{
    // The owner's stop waits for the whole process, and the studio's own stop
    // may take the engine's whole ceiling: the margin covers what follows it.
    private static readonly TimeSpan StopWait = EngineSetup.ShutdownCeiling + TimeSpan.FromSeconds(15);

    private readonly IHost _host;

    private ServiceOwner(IHost host)
    {
        _host = host;
    }

    // Asked by the service manager to stop, perhaps before any host ran.
    public bool StopAsked => _host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping.IsCancellationRequested;

    // Stopping the service waits for this host to stop, which happens once the
    // process is done, so for as long as the engine lets every run in flight
    // answer its PLC. Under Windows, shutting the computer down does not wait:
    // Windows then allows every service a few seconds in all.
    [SupportedOSPlatform("windows")]
    public static async Task<ServiceOwner> StartAsync()
    {
        HostApplicationBuilder builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Services.AddWindowsService();
        builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = StopWait);
        IHost host = builder.Build();
        await host.StartAsync();
        return new ServiceOwner(host);
    }

    // The app stops when the service manager stops the service.
    public IDisposable Follow(IHost app)
    {
        ArgumentNullException.ThrowIfNull(app);
        IHostApplicationLifetime lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();
        return _host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping.Register(lifetime.StopApplication);
    }

    // The exit code decides whether the service manager starts DataRelay
    // again (failureflag).
    public async Task StopAsync(int exitCode)
    {
        if (OperatingSystem.IsWindows())
        {
            PassOn(_host.Services.GetService<IHostLifetime>(), exitCode);
        }

        await _host.StopAsync();
    }

    // The service manager reads the code the lifetime reports with the
    // service's stop, never the process's own: without this it reads 0.
    // The code goes as a Win32 one, not as a service-specific error: Windows
    // words both kinds from its own message table, so DataRelay's own code
    // would read just as wrongly in the event log.
    [SupportedOSPlatform("windows")]
    public static void PassOn(IHostLifetime? lifetime, int exitCode)
    {
        if (lifetime is ServiceBase service)
        {
            service.ExitCode = exitCode;
        }
    }

    public void Dispose() => _host.Dispose();
}
