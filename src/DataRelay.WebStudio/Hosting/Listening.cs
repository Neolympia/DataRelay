namespace DataRelay.WebStudio.Hosting;

// Everything the studio listens on: the local channel always; the local port
// when the page is served, at LocalUrl; the network over HTTPS when one is
// named. Without the local port (--no-web) nothing listens on the network and
// no page is served: only the routes, on the channel.
public sealed record Listening(LocalChannel Channel, string? LocalUrl = null, HttpsEndpoint? Network = null)
{
    public bool Page => LocalUrl is not null;
}
