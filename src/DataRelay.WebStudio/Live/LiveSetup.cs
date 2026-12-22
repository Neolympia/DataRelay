using System.Security.Claims;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Live;

public static class LiveSetup
{
    // A channel stays open only while mayWatch holds for its principal: its
    // session still valid and still allowed to view the state, as a request
    // is checked each time. The start says what that means, so the channel
    // knows nothing of accounts.
    public static IServiceCollection AddLive(this IServiceCollection services, Func<IServiceProvider, Func<ClaimsPrincipal, bool>> mayWatch)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(mayWatch);

        services.AddSignalR().AddJsonProtocol(options => StateJson.Configure(options.PayloadSerializerOptions));
        services.AddSingleton(provider => new LiveConnections(mayWatch(provider)));
        services.AddHostedService<LiveBroadcaster>();
        return services;
    }
}
