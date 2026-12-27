using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Live;

// A page from another site, or from another port of the same host, which a
// browser counts as the same site and sends the session cookie to, can open a
// WebSocket here: a WebSocket asks nobody's permission, and the channel shows
// the plant's state. So a channel opens only through a negotiation, the
// request that hands out its connection token, and a negotiation needs the
// studio's own header or a key, which such a page cannot add without this
// server allowing it. A token never read cannot be guessed.
public sealed class LiveChannelGuard(RequestDelegate next)
{
    public const string Path = "/hub/live";

    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!context.Request.Path.StartsWithSegments(Path, out PathString rest))
        {
            return next(context);
        }

        // However it ends, since the route takes a slash after it too.
        bool allowed = rest.StartsWithSegments("/negotiate")
            ? StudioRequestsOnly.FromStudioOrKey(context.Request)
            : !string.IsNullOrEmpty(context.Request.Query["id"]);
        return allowed
            ? next(context)
            : Results.Problem(statusCode: StatusCodes.Status403Forbidden, detail: $"The live channel opens through a negotiation with the {StudioRequestsOnly.Header} header or a key.").ExecuteAsync(context);
    }
}
