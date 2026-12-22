namespace DataRelay.WebStudio.Aliases;

public static class AliasesSetup
{
    public static IServiceCollection AddAliases(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<LogTranslator>();
        return services;
    }
}
