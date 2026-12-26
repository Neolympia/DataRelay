using DataRelay.WebStudio.Access;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

// A session as a test holds it, its cookie and its proof, to send by hand:
// a copy no browser's sign-out can reach.
internal sealed record SessionCopy(string Cookie, string Proof)
{
    public static SessionCopy Of(HttpResponseMessage opened)
    {
        ArgumentNullException.ThrowIfNull(opened);
        string cookie = string.Join("; ", opened.Headers.GetValues("Set-Cookie")
            .Where(cookie => cookie.StartsWith("DataRelay.Session", StringComparison.Ordinal))
            .Select(cookie => cookie.Split(';')[0]));
        return new SessionCopy(cookie, Assert.Single(opened.Headers.GetValues(SessionProof.Header)));
    }

    public void SendWith(HttpRequestMessage request)
    {
        ArgumentNullException.ThrowIfNull(request);
        request.Headers.Add("Cookie", Cookie);
        request.Headers.Add(SessionProof.Header, Proof);
    }
}
