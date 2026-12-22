using DataRelay.Engine.Secrets;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DataRelay.WebStudio.AuditCopy;

public static class AuditCopySetup
{
    // Where the copy's target and progress are kept, under the data key: the
    // server the log goes to is no business of the disk's.
    public static SealedFolder FolderIn(string dataDirectory, DataSeal seal) => new(DirectoryIn(dataDirectory), "audit copy", seal);

    public static string DirectoryIn(string dataDirectory) => Path.Combine(dataDirectory, "audit-copy");

    public static IServiceCollection AddAuditCopy(this IServiceCollection services, string dataDirectory, DataSeal seal)
    {
        SealedFolder folder = FolderIn(dataDirectory, seal);

        services.AddSingleton(new AuditCopySettings(folder));
        services.AddSingleton(new AuditCopyProgress(folder));
        services.AddSingleton(AuditCopyTiming.Product);
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<AuditCopier>();
        services.AddSingleton<AuditCopyChanges>();
        services.AddHostedService(provider => provider.GetRequiredService<AuditCopier>());
        return services;
    }
}
