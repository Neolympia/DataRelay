namespace DataRelay.WebStudio.Hosting;

// Where the pages served while the data key is locked or will not open
// answer: the local port always, and the network too when whoever installs
// asks for it. Off by default, so a service whose desk is at the machine
// keeps those pages off the network; a container, whose local port nobody
// outside can reach, needs them there.
public sealed record KeyPages(string LocalUrl, NetworkListening? Network)
{
    public const string Variable = "DATARELAY_KEY_PAGES_ON_NETWORK";

    public bool OnNetwork => Network is not null;

    // Whose word is taken for a client's address and scheme, as in the studio.
    public TrustedProxies Proxies { get; init; } = TrustedProxies.None;

    internal static KeyPages? FromEnvironment(string localUrl, NetworkListening? listening, out string? error) =>
        Parse(Environment.GetEnvironmentVariable(Variable), localUrl, listening, out error);

    // "true" or "false". As for the other settings, a value that cannot be
    // understood stops the start rather than being guessed at, and so does
    // asking for the network with nowhere on it to listen.
    public static KeyPages? Parse(string? text, string localUrl, NetworkListening? listening, out string? error)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(localUrl);
        error = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return new KeyPages(localUrl, null);
        }

        if (!bool.TryParse(text, out bool onNetwork))
        {
            error = $"{Variable}: '{text}' is neither true nor false.";
            return null;
        }

        if (!onNetwork)
        {
            return new KeyPages(localUrl, null);
        }

        if (listening is null)
        {
            error = $"{Variable} is true, but {NetworkListening.Variable} names nowhere on the network to listen.";
            return null;
        }

        return new KeyPages(localUrl, listening);
    }

    // The studio's own certificate opens under the data key, which these
    // pages are served without: they show the plant's, or one made for this
    // start alone and never written, whose fingerprint in the log is what a
    // person compares with the browser's. Null, with no error, off the
    // network; the caller disposes it.
    public HttpsCertificate? OpenCertificate(TimeProvider clock, out string? error)
    {
        ArgumentNullException.ThrowIfNull(clock);
        error = null;
        return Network is null ? null : HttpsCertificate.ForKeyPages(clock, out error);
    }

    // Where other computers reach the pages, said in the log; null off the
    // network.
    public HttpsEndpoint? On(HttpsCertificate? certificate, ILogger report)
    {
        ArgumentNullException.ThrowIfNull(report);
        if (Network is null || certificate is null)
        {
            return null;
        }

        var endpoint = new HttpsEndpoint(Network, certificate);
        StartupReport.WriteKeyPagesOnNetwork(report, endpoint);
        return endpoint;
    }
}
