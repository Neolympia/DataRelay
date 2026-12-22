using DataRelay.Engine.Hosting;

namespace DataRelay.WebStudio.Credentials;

public static class CredentialsSetup
{
    // The credentials the stations name come from whoever keeps the stations
    // (INamedCredentials), registered beside them.
    public static IServiceCollection AddCredentials(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton(provider =>
        {
            EngineStartup startup = provider.GetRequiredService<EngineStartup>();
            return new CredentialRegister(provider.GetRequiredService<INamedCredentials>(), startup.Secrets, startup.Catalog);
        });
        services.AddSingleton<CredentialChanges>();
        services.AddSingleton(provider =>
        {
            EngineStartup startup = provider.GetRequiredService<EngineStartup>();
            return new DatabaseStandings(startup.Secrets, startup.Catalog, TimeProvider.System);
        });
        return services;
    }
}
