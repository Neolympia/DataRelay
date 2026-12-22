using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DataRelay.Engine.Logs;

// A wrapper around the logger factory the container hands out. The factory
// itself is wrapped, not each provider: the factory picks every filter by
// its provider's type, and a provider wrapped would lose them all. The
// factory wrapped stays registered under a key of its own, so the container
// still builds and disposes it, and wrappers stack in the order they are
// added. The logging must be registered first.
public static class LoggerFactoryWrap
{
    public static IServiceCollection WrapLoggerFactory(this IServiceCollection services, Func<IServiceProvider, ILoggerFactory, ILoggerFactory> wrap)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(wrap);
        int index = services.ToList().FindLastIndex(service => service.ServiceType == typeof(ILoggerFactory) && !service.IsKeyedService);
        if (index < 0)
        {
            throw new InvalidOperationException("The logging must be registered before its factory is wrapped.");
        }

        ServiceDescriptor factory = services[index];
        var key = new object();
        services[index] = ServiceDescriptor.Singleton<ILoggerFactory>(container => wrap(container, container.GetRequiredKeyedService<ILoggerFactory>(key)));
        services.Add(AsKeyed(factory, key));
        return services;
    }

    private static ServiceDescriptor AsKeyed(ServiceDescriptor factory, object key) =>
        factory.ImplementationInstance is { } instance ? ServiceDescriptor.KeyedSingleton(typeof(ILoggerFactory), key, instance)
        : factory.ImplementationFactory is { } make ? ServiceDescriptor.KeyedSingleton(typeof(ILoggerFactory), key, (container, _) => make(container))
        : ServiceDescriptor.KeyedSingleton(typeof(ILoggerFactory), key, factory.ImplementationType!);
}
