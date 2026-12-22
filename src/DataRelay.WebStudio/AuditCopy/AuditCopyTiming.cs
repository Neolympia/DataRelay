namespace DataRelay.WebStudio.AuditCopy;

// The pace of the copy, fixed in the product and shorter in the tests.
//
// ResentAfterLoss is there because syslog over TLS has no acknowledgement: a
// write only says the bytes reached this machine's network buffers. When a
// connection is lost, the last entries may have gone with it, so that many are
// sent again; the size is what those buffers hold of lines of a few hundred
// bytes. Settling is how long a connection must stay open to count as one, so
// a server that accepts and closes at once does not look as if it had returned.
// MostLinesAtOnce and RestBetweenChunks cap the first copy of a large
// log at about 2000 lines a second, so it does not swamp a factory's server.
public sealed record AuditCopyTiming(
    TimeSpan Connecting,
    TimeSpan Writing,
    TimeSpan Settling,
    TimeSpan FirstRetry,
    TimeSpan LastRetry,
    TimeSpan InterruptedAfter,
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
        ResentAfterLoss: 500,
        MostLinesAtOnce: 200,
        RestBetweenChunks: TimeSpan.FromMilliseconds(100));
}
