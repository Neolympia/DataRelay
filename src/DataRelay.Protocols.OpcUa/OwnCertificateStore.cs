using System.Security.Cryptography;
using DataRelay.Engine.Pieces;
using Opc.Ua;
using Opc.Ua.Security.Certificates;

namespace DataRelay.Protocols.OpcUa;

// The engine's own certificates as the SDK loaded them at the start.
public sealed class OwnCertificateStore(OpcUaClient client) : IOwnCertificates
{
    public IReadOnlyList<OwnCertificate> List()
    {
        using CertificateEntryCollection own = client.Configuration.CertificateManager.SnapshotApplicationCertificates();
        return
        [
            .. own.Select(entry => new OwnCertificate(
                entry.Certificate.Thumbprint,
                Convert.ToHexString(SHA256.HashData(entry.Certificate.RawData)),
                entry.Certificate.Subject,
                new CertificateIdentifier { CertificateType = entry.CertificateType }.CertificateTypeString ?? entry.CertificateType.ToString(),
                new DateTimeOffset(entry.Certificate.NotBefore.ToUniversalTime(), TimeSpan.Zero),
                new DateTimeOffset(entry.Certificate.NotAfter.ToUniversalTime(), TimeSpan.Zero)))
        ];
    }
}
