namespace DataRelay.WebStudio.Common;

public static class CapabilityEndpoints
{
    // Each capability is an authorization policy of the same name, which the
    // access setup registers; an endpoint only has to say which one it needs.
    // It is asked again once the request's body is in, right before the work:
    // whoever sends the body decides how long that takes, and may have lost
    // the capability, or the account, meanwhile.
    public static TBuilder Requires<TBuilder>(this TBuilder builder, Capability capability)
        where TBuilder : IEndpointConventionBuilder
    {
        return builder
            .RequireAuthorization(capability.ToString())
            .AddEndpointFilter(async (context, next) =>
                context.HttpContext.RequestServices.GetRequiredService<CapabilitiesNow>()(context.HttpContext.User) is not { } now ? Results.Unauthorized()
                : now.Contains(capability) ? await next(context)
                : Results.StatusCode(StatusCodes.Status403Forbidden));
    }
}
