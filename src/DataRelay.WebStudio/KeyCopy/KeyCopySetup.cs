using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.KeyCopy;

public static class KeyCopySetup
{
    public static IServiceCollection AddKeyCopy(this IServiceCollection services, DataSeal seal, PasswordFile file, string dataDirectory)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton(new KeyCopyFile(file));
        services.AddSingleton(LastKeyCopy.In(dataDirectory));
        services.AddSingleton(provider => new KeyCopies(
            seal,
            provider.GetRequiredService<KeyCopyFile>(),
            provider.GetRequiredService<LastKeyCopy>(),
            TimeProvider.System));
        return services;
    }
}
