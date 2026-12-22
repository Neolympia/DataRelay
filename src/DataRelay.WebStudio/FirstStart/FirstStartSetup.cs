using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.KeyCopy;
using DataRelay.WebStudio.Snapshot;

namespace DataRelay.WebStudio.FirstStart;

public static class FirstStartSetup
{
    // Builds on the snapshot and the key copy, registered by their own
    // modules.
    public static IServiceCollection AddFirstStart(this IServiceCollection services, DataSeal seal, string dataDirectory)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton(provider => new FirstStartRestore(
            seal,
            provider.GetRequiredService<InstallationSnapshot>(),
            provider.GetRequiredService<KeyCopyFile>(),
            provider.GetRequiredService<LastKeyCopy>(),
            dataDirectory,
            TimeProvider.System));
        services.AddSingleton<StartAgain>();
        return services;
    }
}
