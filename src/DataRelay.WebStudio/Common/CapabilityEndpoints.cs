namespace DataRelay.WebStudio.Common;

public static class CapabilityEndpoints
{
    // Each capability is an authorization policy of the same name, which the
    // access setup registers; an endpoint only has to say which one it needs.
    public static TBuilder Requires<TBuilder>(this TBuilder builder, Capability capability)
        where TBuilder : IEndpointConventionBuilder
    {
        return builder.RequireAuthorization(capability.ToString());
    }
}
