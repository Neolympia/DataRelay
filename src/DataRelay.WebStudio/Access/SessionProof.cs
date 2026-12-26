using System.Security.Cryptography;
using System.Text;
using DataRelay.WebStudio.Common;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;

namespace DataRelay.WebStudio.Access;

// The other half of a session. A browser sends the cookie to every port of
// the host, another account's server on this computer included, which could
// then use it as its own. So a session is opened with a secret too, given
// once in a header of the answer: the page keeps it where its own origin
// alone reads, port included, and sends it with every request. The cookie
// holds only its hash, which is the session's id.
public static class SessionProof
{
    public const string Header = "X-DataRelay-Session";

    // The id of a session just opened, its proof handed over in the answer.
    public static string Give(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        string proof = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        response.Headers[Header] = proof;
        return SessionOf(proof);
    }

    // Two requests come from the page without any header of its own, and
    // neither gives anything to who holds the cookie alone: a controller's
    // script, which import() loads and is the same for everybody, and the live
    // channel's own connection, whose token only the negotiation gives out,
    // and that one carries the proof.
    public static bool StandsBehind(HttpContext context, string? session)
    {
        ArgumentNullException.ThrowIfNull(context);
        EndpointMetadataCollection? asked = context.GetEndpoint()?.Metadata;
        return asked?.GetMetadata<ImportedByThePage>() is not null
            || (asked?.GetMetadata<HubMetadata>() is not null && asked.GetMetadata<NegotiateMetadata>() is null)
            || SessionOf(context.Request.Headers[Header].ToString()) == session;
    }

    private static string SessionOf(string proof) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(proof)));
}
