namespace DataRelay.Protocols.OpcUa;

// OPC UA counts a subscription's keep-alive and lifetime in publishing
// intervals, and the interval is the server's to grant: the same counts last
// ten times less on a server that publishes ten times faster. The times are
// what matters here - how often a server with nothing to say answers, how
// long it keeps a subscription nobody collects - so the counts follow the
// interval.
internal readonly record struct SubscriptionCounts(uint KeepAlive, uint Lifetime)
{
    // The server says it is alive this often when no start condition changes.
    private const double KeepAliveMs = 1_000;

    // The server drops the subscription after this long without a client
    // collecting from it.
    private const double LifetimeMs = 10_000;

    internal static SubscriptionCounts For(double publishingIntervalMs)
    {
        // A granted interval is positive; anything else would divide by zero.
        double interval = Math.Max(publishingIntervalMs, 1);
        uint keepAlive = Math.Max(1, (uint)Math.Ceiling(KeepAliveMs / interval));

        // OPC UA wants a lifetime of at least three keep-alives, which only
        // an interval of seconds brings into play.
        uint lifetime = Math.Max(keepAlive * 3, (uint)Math.Ceiling(LifetimeMs / interval));
        return new SubscriptionCounts(keepAlive, lifetime);
    }
}
