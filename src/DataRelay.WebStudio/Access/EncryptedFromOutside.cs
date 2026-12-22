using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Access;

// Plain HTTP from outside this machine is refused whole: the page, its files,
// the API and the live channel. Refusing only the request that carries a
// password would come too late, since by then the password has crossed the
// network in clear; refusing the page means nobody is ever shown a sign-in
// form to type it into. Kestrel opens plain HTTP only on loopback and on the
// local channel, so such a request can only come through a reverse proxy
// serving its clients over HTTP, or from a page of another site that pointed
// its own name at this computer (ThisComputer). A request a proxy marked as forwarded counts
// as coming from outside, since its address cannot be taken at its word.
public sealed partial class EncryptedFromOutside(RequestDelegate next, ILogger<EncryptedFromOutside> logger)
{
    // English only and without forms or scripts: it is shown before anyone
    // has chosen a language, and it must offer nothing to type into.
    private const string Page = """
        <!doctype html>
        <html lang="en">
        <head><meta charset="utf-8"><title>DataRelay: HTTPS only</title></head>
        <body>
        <h1>DataRelay answers only over HTTPS from another computer</h1>
        <p>This page reached DataRelay over plain HTTP, where anyone on the network could read what you type. Open DataRelay at its https:// address.</p>
        </body>
        </html>
        """;

    private int _reported;

    private static bool Exposed(HttpContext context) => !context.Request.IsHttps && !ThisComputer.Asked(context);

    // The API and the live channel are read by programs, which get the
    // refusal every other API answer uses; everything else is for a browser.
    private static bool ForPrograms(PathString path) =>
        path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase) || path.StartsWithSegments("/hub", StringComparison.OrdinalIgnoreCase);

    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!Exposed(context))
        {
            return next(context);
        }

        if (Interlocked.Exchange(ref _reported, 1) == 0)
        {
            Log.Refused(logger, context.Request.Path.Value ?? string.Empty, context.Connection.RemoteIpAddress?.ToString() ?? "an unknown address");
        }

        if (ForPrograms(context.Request.Path))
        {
            return new Refusal(
                "access.notEncrypted",
                "DataRelay answers only over HTTPS from another computer. Open it at its https:// address.")
                .As(StatusCodes.Status403Forbidden)
                .ExecuteAsync(context);
        }

        return Results.Content(Page, "text/html; charset=utf-8", statusCode: StatusCodes.Status403Forbidden).ExecuteAsync(context);
    }

    private static partial class Log
    {
        [LoggerMessage(6101, LogLevel.Warning, "A request to {Path} from {Address} came over plain HTTP from outside this machine, or was sent to a name other than localhost, and was refused. A reverse proxy in front of DataRelay must serve its clients over HTTPS, send X-Forwarded-Proto and be listed among the trusted proxies.")]
        public static partial void Refused(ILogger logger, string path, string address);
    }
}
