namespace DataRelay.WebStudio.Common;

// Marks what the page asks again and again with nobody at it: such a request
// does not lengthen the session, or a page left open would never sign its
// person out. A route asked so every time carries the mark; one the page also
// asks for the person at it is told apart by the header.
public sealed class AskedByThePageItself
{
    public const string Header = "X-DataRelay-Unattended";

    public static AskedByThePageItself Mark { get; } = new();

    public static bool Is(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.GetEndpoint()?.Metadata.GetMetadata<AskedByThePageItself>() is not null
            || context.Request.Headers.ContainsKey(Header);
    }
}
