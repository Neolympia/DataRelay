using DataRelay.Engine.Pieces;

namespace DataRelay.Testing;

// The certificates of one protocol: those given, each answered for by
// thumbprint, and every change asked of it remembered.
public sealed class KeptCertificates(params PlcCertificate[] certificates) : IPlcCertificates
{
    public List<string> Asked { get; } = [];

    public Task<IReadOnlyList<PlcCertificate>> ListAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<PlcCertificate>>(certificates);

    public Task<bool> TrustAsync(string thumbprint, CancellationToken ct) => Holds(thumbprint);

    public Task<bool> DistrustAsync(string thumbprint, CancellationToken ct) => Holds(thumbprint);

    public Task<bool> DiscardAsync(string thumbprint, CancellationToken ct) => Holds(thumbprint);

    private Task<bool> Holds(string thumbprint)
    {
        Asked.Add(thumbprint);
        return Task.FromResult(certificates.Any(certificate => certificate.Thumbprint == thumbprint));
    }
}
