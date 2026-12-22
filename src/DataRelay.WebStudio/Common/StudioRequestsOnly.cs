namespace DataRelay.WebStudio.Common;

// Any page open in the same browser can send requests to this port, and one
// on another port of the same host counts as the same site and gets the
// session cookie with them. Reads are no safer than changes: some open a
// browsing session on a PLC, go to the database or read the whole audit log.
// A header of our own, or a key, cannot be added by such a page without the
// browser first asking this server's permission, which it never gives, so
// every request to the API needs one of the two. A controller's script for
// the page is the one exception: the page loads it with import(), which
// cannot add a header, and it is part of the product, as the page is.
public sealed class StudioRequestsOnly(RequestDelegate next)
{
    public const string Header = "X-DataRelay";

    private static readonly PathString Api = "/api";

    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        bool allowed = !context.Request.Path.StartsWithSegments(Api)
            || context.GetEndpoint()?.Metadata.GetMetadata<ImportedByThePage>() is not null
            || FromStudioOrKey(context.Request);
        return allowed
            ? next(context)
            : Results.Problem(statusCode: StatusCodes.Status403Forbidden, detail: $"Requests need the {Header} header or a key.").ExecuteAsync(context);
    }

    // Only a key's own scheme counts: a browser adds a Basic Authorization
    // by itself once a proxy in front has asked for one, never a Bearer.
    public static bool FromStudioOrKey(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Headers.ContainsKey(Header)
            || request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase);
    }
}
