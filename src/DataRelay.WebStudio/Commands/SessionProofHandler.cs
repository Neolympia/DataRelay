using DataRelay.WebStudio.Access;

namespace DataRelay.WebStudio.Commands;

// A client that keeps a session's proof as the page does: taken from the
// answer that opened the session, sent with every request after it.
public sealed class SessionProofHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    private volatile string? _proof;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_proof is { } proof)
        {
            request.Headers.Add(SessionProof.Header, proof);
        }

        HttpResponseMessage response = await base.SendAsync(request, cancellationToken);
        if (response.Headers.TryGetValues(SessionProof.Header, out IEnumerable<string>? given))
        {
            _proof = given.Single();
        }

        return response;
    }
}
