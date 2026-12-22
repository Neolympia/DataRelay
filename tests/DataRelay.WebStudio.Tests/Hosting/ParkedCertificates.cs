using System.Collections.Concurrent;
using DataRelay.Engine.Pieces;

namespace DataRelay.WebStudio.Tests.Hosting;

// The PLC certificates of the studio's test protocol, kept in memory: a PLC
// refused is parked as rejected, and each change moves a certificate only
// from where the real stores would take it from. The real stores are tried
// in the protocol's own tests (PlcCertificateStoresTests).
internal sealed class ParkedCertificates : IPlcCertificates
{
    private readonly ConcurrentDictionary<string, PlcCertificate> _kept = new(StringComparer.Ordinal);

    // A PLC refused, as the protocol parks it, with the stations that
    // presented it and whether an authority of its chain lacks a revocation
    // list; its thumbprint.
    public string Park(string name, IReadOnlyList<string>? stations = null, bool revocationListMissing = false)
    {
        string thumbprint = Convert.ToHexString(Guid.NewGuid().ToByteArray()) + "00000000";
        DateTimeOffset now = DateTimeOffset.UtcNow;
        _kept[thumbprint] = new PlcCertificate(
            thumbprint,
            new string('A', 64),
            Subject(name),
            Subject(name),
            $"urn:plc:{name}",
            now.AddDays(-1),
            now.AddYears(1),
            CertificateStanding.Rejected,
            RevocationListMissing: revocationListMissing,
            stations ?? []);
        return thumbprint;
    }

    public static string Subject(string name) => $"CN={name} PLC";

    public Task<IReadOnlyList<PlcCertificate>> ListAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<PlcCertificate>>([.. _kept.Values]);

    public Task<bool> TrustAsync(string thumbprint, CancellationToken ct) =>
        Task.FromResult(Move(thumbprint, CertificateStanding.Rejected, CertificateStanding.Trusted));

    public Task<bool> DistrustAsync(string thumbprint, CancellationToken ct) =>
        Task.FromResult(Move(thumbprint, CertificateStanding.Trusted, CertificateStanding.Rejected));

    public Task<bool> DiscardAsync(string thumbprint, CancellationToken ct) =>
        Task.FromResult(_kept.TryGetValue(thumbprint, out PlcCertificate? kept)
            && kept.Standing == CertificateStanding.Rejected
            && _kept.TryRemove(thumbprint, out _));

    private bool Move(string thumbprint, CertificateStanding from, CertificateStanding to) =>
        _kept.TryGetValue(thumbprint, out PlcCertificate? kept)
            && kept.Standing == from
            && _kept.TryUpdate(thumbprint, kept with { Standing = to }, kept);
}
