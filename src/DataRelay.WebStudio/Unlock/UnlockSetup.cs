using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;

namespace DataRelay.WebStudio.Unlock;

public static class UnlockSetup
{
    // The administrators' slots answer to Access as IAdministratorSlots: one
    // instance under both names, so one turn at a time holds for both.
    public static IServiceCollection AddKeyPasswords(this IServiceCollection services, DataSeal seal, SlotKeeper keeper, KeySlots slots, bool fromNetwork)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton(new KeyPasswords(seal, keeper, slots, fromNetwork));
        services.AddSingleton<AdministratorSlots>();
        services.AddSingleton<IAdministratorSlots>(provider => provider.GetRequiredService<AdministratorSlots>());
        return services;
    }
}
