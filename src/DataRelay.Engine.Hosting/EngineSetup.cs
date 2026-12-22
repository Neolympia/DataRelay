using DataRelay.Controllers.Siemens;
using DataRelay.Databases.SqlServer;
using DataRelay.Engine.Dispatch;
using DataRelay.Engine.Logs;
using DataRelay.Engine.Observability;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Runtime;
using DataRelay.Engine.Search;
using DataRelay.Engine.Secrets;
using DataRelay.Protocols.OpcUa;
using DataRelay.Probes.Profinet;
using DataRelay.Probes.Profinet.Siemens;
using DataRelay.Probes.Snmp;
using DataRelay.Probes.Snmp.Siemens;
using DataRelay.Protocols.OpcUa.Siemens;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DataRelay.Engine.Hosting;

// The pieces compiled in, and the engine registered in a host's services
// from what EnginePreparation hands back.
public static class EngineSetup
{
    // The host's own limit sits a little past the engine's wait for runs in
    // flight, so the host never cuts the engine off before it has logged what
    // it had to leave unfinished.
    public static readonly TimeSpan ShutdownCeiling = EngineService.DefaultStopDeadline + TimeSpan.FromSeconds(5);

    // The pieces compiled in, the one place that lists them: Siemens, over
    // OPC UA through its dialect, with SQL Server, and found by SNMP and
    // PROFINET through their bridges. Every host hands this to whatever reads
    // a station or a credential and to the engine's start
    // (EnginePreparation.PrepareAsync), and a command at the terminal reads
    // it with no engine running.
    public static PieceCatalog Catalog { get; } = new(
        [SiemensController.Instance], [new OpcUaProtocol()], [SiemensDialect.Instance], [new SqlServerProvider()],
        [new SnmpProbe(), new ProfinetProbe()], [SiemensSnmp.Instance, SiemensProfinet.Instance]);

    // The floors the catalog's protocols set on their libraries' logs
    // (IPlcProtocol.LogFloors), on every logging setup of a host, never
    // lowered by the configuration (LogFloors).
    public static ILoggingBuilder QuietPieces(this ILoggingBuilder logging, PieceCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(logging);
        ArgumentNullException.ThrowIfNull(catalog);
        foreach ((string category, LogLevel floor) in catalog.Protocols.SelectMany(protocol => protocol.LogFloors))
        {
            logging.Services.AddLogFloor(category, floor);
        }

        return logging;
    }

    public static IServiceCollection AddEngine(this IServiceCollection services, EngineStartup startup)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(startup);

        services.AddSingleton(startup);
        services.AddSingleton(startup.Aliases);
        services.AddSingleton(startup.Stations);
        services.AddSingleton(startup.Secrets);
        services.AddSingleton<ISecretResolver>(startup.Secrets);
        services.AddSingleton(startup.Catalog);
        // Each protocol put to work through a factory, so the container
        // disposes it at shutdown with what it was prepared with. The
        // container disposes only what it was asked for: the supervisor asks
        // for the session factory, and so for every protocol, whenever the
        // engine starts.
        foreach (IPreparedProtocol prepared in startup.Protocols)
        {
            services.AddSingleton(provider => prepared.Run(provider.GetRequiredService<ILoggerFactory>()));
        }

        services.AddSingleton<PlcProtocols>();
        services.AddSingleton<IPlcSessionFactory>(provider => provider.GetRequiredService<PlcProtocols>());
        services.AddSingleton<IPlcCertificates, ProtocolCertificates>();
        services.AddSingleton<ProtocolOwnCertificates>();
        services.AddSingleton<IStationExecutors, ProcedureExecutors>();
        services.AddSingleton(_ => new EngineState(startup.Stations));
        services.AddSingleton<StationSupervisor>();
        // Its probes are started when the first search is asked for: a host
        // that never searches opens nothing for one.
        services.AddSingleton(provider => DeviceSearch.OnThisComputer(
            startup.Catalog, provider.GetRequiredService<PlcProtocols>(), provider.GetRequiredService<ILoggerFactory>()));
        services.AddHostedService<EngineService>();

        // Shutting down waits for every run in flight to answer its PLC, up
        // to the engine's own deadline. The host's 30 second default would cut
        // a slow stored procedure off exactly when it should be let finish,
        // and must not cut the engine off before it has logged what it could
        // not wait for. Whatever supervises the process (systemd, the Windows
        // service manager) has to allow at least as much.
        services.Configure<HostOptions>(options => options.ShutdownTimeout = ShutdownCeiling);

        return services;
    }
}
