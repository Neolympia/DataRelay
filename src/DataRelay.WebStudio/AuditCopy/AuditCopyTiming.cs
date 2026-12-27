namespace DataRelay.WebStudio.AuditCopy;

// The pace of the copy, fixed in the product and shorter in the tests.
//
// ArrivedAfter and ResentAfterLoss are there because syslog over TLS has no
// acknowledgement: a write only says the bytes reached this machine's network
// buffers. Bytes the network drops end the connection within a quarter of an
// hour (Linux's own limit, Windows' is shorter), so an entry is taken for
// arrived once its connection has outlived it by more than that; the ones
// after it go again when the connection is lost, and so do as many before it
// as those buffers hold of lines of a few hundred bytes, for a server that
// keeps the connection open and stops reading. Settling is how long a
// connection must stay open to count as one, so a server that accepts and
// closes at once does not look as if it had returned; InterruptedAfter is also
// how long it must stay open for an outage to be over.
// MostLinesAtOnce and RestBetweenChunks cap the first copy of a large
// log at about 2000 lines a second, so it does not swamp a factory's server.
public sealed record AuditCopyTiming(
    TimeSpan Connecting,
    TimeSpan Writing,
    TimeSpan Settling,
    TimeSpan FirstRetry,
    TimeSpan LastRetry,
    TimeSpan InterruptedAfter,
    TimeSpan ArrivedAfter,
    int ResentAfterLoss,
    int MostLinesAtOnce,
    TimeSpan RestBetweenChunks)
{
    public static readonly AuditCopyTiming Product = new(
        Connecting: TimeSpan.FromSeconds(10),
        Writing: TimeSpan.FromSeconds(30),
        Settling: TimeSpan.FromSeconds(2),
        FirstRetry: TimeSpan.FromSeconds(5),
        LastRetry: TimeSpan.FromSeconds(60),
        InterruptedAfter: TimeSpan.FromMinutes(1),
        ArrivedAfter: TimeSpan.FromMinutes(20),
        ResentAfterLoss: 500,
        MostLinesAtOnce: 200,
        RestBetweenChunks: TimeSpan.FromMilliseconds(100));
}
