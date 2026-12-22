namespace DataRelay.WebStudio.Hosting;

// What every answer tells the browser, error pages included: never show the
// studio inside another site's frame, where a hidden button could be clicked
// on somebody's behalf; never read a file as anything but the type it is
// served as; never pass the studio's address on to a site a link leads to;
// run, load and connect to nothing but the studio itself, so text slipped
// into a page could not run a script of its own; use no camera, microphone or
// position, which the studio never needs; and share no window with a page of
// another site that opened it or that it opens. Styles alone may be inline,
// because the transaction editor writes its own at run time; a style cannot
// run anything.
//
// How long an answer is kept:
// - Never, under the API and the live channel, refusals included: they hold
//   the plant's names, accounts and audit records, which a shared computer's
//   cache or a proxy would otherwise hand to the next person.
// - A year, under /assets: the page's build names each of those files after
//   its content, so a new page names new files and a name never changes.
// - Anything else, the page's own address first, is asked again each time
//   (an unchanged file is answered by its ETag, without its body): a page
//   kept from before an update would name files that are gone.
internal static class BrowserSafeguards
{
    private const string Policy =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; " +
        "font-src 'self' data:; connect-src 'self'; media-src 'self'; object-src 'none'; base-uri 'none'; " +
        "form-action 'self'; frame-ancestors 'none'";

    private const string KeptForAYear = "max-age=31536000, immutable";

    public static Task ApplyAsync(HttpContext context, RequestDelegate next)
    {
        IHeaderDictionary headers = context.Response.Headers;
        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "DENY";
        headers.ContentSecurityPolicy = Policy;
        headers["Referrer-Policy"] = "no-referrer";
        headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
        headers["Cross-Origin-Opener-Policy"] = "same-origin";
        PathString path = context.Request.Path;
        if (path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase) || path.StartsWithSegments("/hub", StringComparison.OrdinalIgnoreCase))
        {
            headers.CacheControl = "no-store";
        }
        else if (path.StartsWithSegments("/assets", StringComparison.OrdinalIgnoreCase))
        {
            // The page's files are served with their own Cache-Control, which
            // asks again since nothing there knows the names hold the content;
            // this one is written over it, as the answer starts.
            context.Response.OnStarting(KeepForAYear, context.Response);
        }
        else
        {
            headers.CacheControl = "no-cache";
        }

        return next(context);
    }

    // A file not found is not kept: the name might be served later.
    private static Task KeepForAYear(object state)
    {
        var response = (HttpResponse)state;
        if (response.StatusCode is StatusCodes.Status200OK or StatusCodes.Status304NotModified)
        {
            response.Headers.CacheControl = KeptForAYear;
        }

        return Task.CompletedTask;
    }
}
