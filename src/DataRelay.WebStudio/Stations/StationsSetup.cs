using DataRelay.Engine.Dispatch;
using DataRelay.Engine.Hosting;
using DataRelay.Engine.Runtime;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Credentials;

namespace DataRelay.WebStudio.Stations;

public static class StationsSetup
{
    // Every part of the stations reads the folder the engine was started
    // from, sealed with the same key.
    public static IServiceCollection AddStations(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton(provider => new OnlineStations(provider.GetRequiredService<EngineStartup>().Sources));
        services.AddSingleton(provider =>
        {
            EngineStartup startup = provider.GetRequiredService<EngineStartup>();
            return new StationFolder(startup.ConfigurationPath, startup.Seal);
        });
        services.AddSingleton(provider =>
        {
            EngineStartup startup = provider.GetRequiredService<EngineStartup>();
            return new StationEditor(
                provider.GetRequiredService<StationFolder>(),
                new OnlineFolder(startup.ConfigurationPath, startup.Seal),
                provider.GetRequiredService<OnlineStations>(),
                provider.GetRequiredService<StationSupervisor>(),
                startup.Secrets,
                new SignatureCheck(),
                provider.GetRequiredService<AuditLog>(),
                startup.Catalog,
                startup.Aliases);
        });
        services.AddSingleton(provider => new StationOverview(
            provider.GetRequiredService<StationFolder>(),
            provider.GetRequiredService<OnlineStations>(),
            provider.GetRequiredService<EngineStartup>().Catalog));
        services.AddSingleton(provider => new StationHosts(
            provider.GetRequiredService<StationFolder>(),
            provider.GetRequiredService<OnlineStations>(),
            provider.GetRequiredService<EngineStartup>().Catalog));
        services.AddSingleton(provider => new ProcedureSignatures(
            provider.GetRequiredService<StationFolder>(),
            provider.GetRequiredService<EngineStartup>().Secrets,
            provider.GetRequiredService<EngineStartup>().Catalog));
        services.AddSingleton(provider => new TransactionSchemas(provider.GetRequiredService<EngineStartup>().Catalog));
        services.AddSingleton(provider => new PlcBrowsing(
            provider.GetRequiredService<StationFolder>(),
            provider.GetRequiredService<PlcProtocols>(),
            provider.GetRequiredService<EngineStartup>().Catalog,
            provider.GetRequiredService<AuditLog>()));
        services.AddSingleton<INamedCredentials>(provider => new StationCredentials(provider.GetRequiredService<StationFolder>()));
        return services;
    }
}
