using System.Net;

namespace DataRelay.WebStudio.Common;

// Whether a request comes from the computer DataRelay runs on: over the local
// channel, which only the account DataRelay runs as and the system's
// administrators can open, or over loopback. A proxy on this computer would
// carry a loopback request from the network, so one a proxy marked as
// forwarded (X-Forwarded-For, Forwarded) does not count; a bare port forward
// adds no header and still passes. A page of another site open in a browser
// here can point its own name at this computer, and the browser then takes
// its requests for that site's own, headers of ours included; they still
// carry the site's name as their host, so over loopback only a request sent
// to localhost or to a loopback address counts. What is asked here is guarded by
// something else too, or is worth nothing to whoever takes it: the first
// account of an installation that holds nothing yet, or a restore that
// needs its key copy's password. The one notion of "local" every rule uses.
//
// A trusted proxy's word replaces the connection's address before any rule
// looks at it, and "127.0.0.1" there is whoever sits at the proxy's own
// computer, or whatever a host of a trusted network wrote. So where proxies
// are trusted MarkElsewhereAsync goes before that: a request is of this
// computer only when every hop it names is.
public static class ThisComputer
{
    public static bool Asked(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (Channel(context) is not null)
        {
            return true;
        }

        return context.Features.Get<Elsewhere>() is null
            && context.Connection.RemoteIpAddress is { } remote
            && IPAddress.IsLoopback(remote)
            && !context.Request.Headers.ContainsKey("X-Forwarded-For")
            && !context.Request.Headers.ContainsKey("Forwarded")
            && NamesThisComputer(context.Request.Host.Host);
    }

    // Before a trusted proxy's word is taken: a connection from another
    // computer, or one that names a hop of another, is marked for Asked.
    public static Task MarkElsewhereAsync(HttpContext context, Func<Task> next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        bool here = context.Connection.RemoteIpAddress is { } remote
            && IPAddress.IsLoopback(remote)
            && context.Request.Headers.GetCommaSeparatedValues("X-Forwarded-For").All(NamesLoopback);
        if (!here)
        {
            context.Features.Set(new Elsewhere());
        }

        return next();
    }

    // An address alone or with its port, as the framework reads a hop.
    private static bool NamesLoopback(string hop) =>
        IPEndPoint.TryParse(hop, out IPEndPoint? from) && IPAddress.IsLoopback(from.Address);

    private static bool NamesThisComputer(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
        || (IPAddress.TryParse(host, out IPAddress? address) && IPAddress.IsLoopback(address));

    // Where a request came from, as the audit log records it: the local
    // channel with the account at its other end, or the address of the
    // connection, the client's own when a declared proxy passed it on.
    public static string? Origin(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Channel(context)?.Origin ?? context.Connection.RemoteIpAddress?.ToString();
    }

    public static bool OverChannel(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Channel(context) is not null;
    }

    private static ChannelConnection? Channel(HttpContext context) => context.Features.Get<ChannelConnection>();

    private sealed class Elsewhere;
}
