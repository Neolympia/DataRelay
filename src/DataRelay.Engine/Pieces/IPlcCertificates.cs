namespace DataRelay.Engine.Pieces;

// The PLC certificates the engine has met, and the operator's say over them.
// Nothing here trusts a certificate on its own: each call is somebody's
// deliberate act, which whoever calls it records. Thumbprint is the SHA-1
// thumbprint, as the stores name a certificate; every call answers false when
// no certificate of that thumbprint stands where the call expects it.
public interface IPlcCertificates
{
    Task<IReadOnlyList<PlcCertificate>> ListAsync(CancellationToken ct);

    // From rejected to trusted. Only the PLC's own certificate becomes
    // trusted; the authorities that came with it are kept to check its chain,
    // which trusts nothing else they sign.
    Task<bool> TrustAsync(string thumbprint, CancellationToken ct);

    // From trusted back to rejected, closing every session opened with it:
    // a PLC nobody trusts any more must not stay connected until its link
    // happens to drop.
    Task<bool> DistrustAsync(string thumbprint, CancellationToken ct);

    // Takes it out of the rejected ones, with the authorities that came with it
    // and that nothing else needs. A PLC that presents it again lands there
    // again.
    Task<bool> DiscardAsync(string thumbprint, CancellationToken ct);
}
