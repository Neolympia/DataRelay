namespace DataRelay.WebStudio.Common;

// Marks a route the page asks again and again with nobody at it: such a
// request does not lengthen the session, or a page left open would never sign
// its person out.
public sealed class AskedByThePageItself
{
    public static AskedByThePageItself Mark { get; } = new();
}
