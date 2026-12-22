using Microsoft.Extensions.DependencyInjection;

namespace DataRelay.Engine.Logs;

public static class LogAliasesSetup
{
    // Every logger the factory hands out hides, whatever provider is added
    // later; this comes after the logging is registered.
    public static IServiceCollection HideLogsBehind(this IServiceCollection services, LogAliases aliases)
    {
        ArgumentNullException.ThrowIfNull(aliases);
        return services.WrapLoggerFactory((_, inner) => new AliasingLoggerFactory(inner, aliases));
    }
}
