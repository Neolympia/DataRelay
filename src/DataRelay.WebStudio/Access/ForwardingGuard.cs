namespace DataRelay.WebStudio.Access;

// Notices requests that still carry X-Forwarded-For once the trusted proxies
// have been dealt with: they came through a proxy nobody declared, or from
// someone writing the header by hand. Either way their address cannot be
// taken at its word - and behind a proxy on this very machine every request
// would otherwise look local, which ThisComputer refuses on the header
// itself - so the first one is reported, since it usually means a proxy was
// put in front of DataRelay and not configured.
public sealed partial class ForwardingGuard(RequestDelegate next, ILogger<ForwardingGuard> logger)
{
    private const string Header = "X-Forwarded-For";

    private int _reported;

    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Request.Headers.ContainsKey(Header) && Interlocked.Exchange(ref _reported, 1) == 0)
        {
            Log.Untrusted(logger, context.Connection.RemoteIpAddress?.ToString() ?? "an unknown address", Hosting.TrustedProxies.Variable);
        }

        return next(context);
    }

    private static partial class Log
    {
        [LoggerMessage(6100, LogLevel.Warning, "A request from {Address} carries X-Forwarded-For, but that address is not a trusted proxy, so the header is ignored. If DataRelay sits behind a reverse proxy, list it in {Variable}.")]
        public static partial void Untrusted(ILogger logger, string address, string variable);
    }
}
