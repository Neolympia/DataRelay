namespace DataRelay.WebStudio.Common;

// A request with an argument missing or that does not read as its type (a
// date that is no date, an action that does not exist), refused by its name
// on a route and on its MCP tool alike, so whoever called learns what to fix.
public static class Malformed
{
    // The routes throw on an argument that will not bind, for MalformedGuard
    // to answer: an app that calls this uses that middleware too, and the
    // other way round.
    public static IServiceCollection ThrowOnMalformed(this IServiceCollection services) =>
        services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);

    public static Reply Parameter(string name) => Reply.No(
        new Refusal("request.invalid", $"The parameter '{name}' is missing or malformed.", new Dictionary<string, object> { ["parameter"] = name }),
        StatusCodes.Status400BadRequest);
}
