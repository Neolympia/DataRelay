using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Snapshot;

public static class SnapshotSetup
{
    public static IServiceCollection AddSnapshot(this IServiceCollection services, SnapshotPlace place, DataSeal seal, PasswordFile file)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton(_ => new InstallationSnapshot(place, new SnapshotFile(seal, file), seal, TimeProvider.System));
        return services;
    }
}
