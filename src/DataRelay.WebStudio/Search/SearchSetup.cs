namespace DataRelay.WebStudio.Search;

public static class SearchSetup
{
    public static IServiceCollection AddSearch(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<PlcSearch>();
        services.AddSingleton<PlcKnocking>();
        return services;
    }
}
