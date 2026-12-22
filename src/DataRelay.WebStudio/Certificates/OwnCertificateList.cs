using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DataRelay.Engine.Dispatch;

namespace DataRelay.WebStudio.Certificates;

// DataRelay's own identity as the certificates page shows it: what a PLC has
// to trust before DataRelay can connect, and what browsers see on the
// network, each with the day it runs out.
public sealed class OwnCertificateList(ProtocolOwnCertificates protocols, IOwnHttpsCertificate https, TimeProvider clock)
{
    public IReadOnlyList<OwnCertificateView> List()
    {
        DateTimeOffset now = clock.GetUtcNow();
        List<OwnCertificateView> certificates =
        [
            .. protocols.List().Select(kept => new OwnCertificateView(
                kept.Protocol.Label,
                kept.Certificate.KeyType,
                kept.Certificate.Sha256,
                kept.Certificate.Subject,
                kept.Certificate.NotBefore,
                kept.Certificate.NotAfter,
                kept.Certificate.NotAfter <= now)),
        ];
        using X509Certificate2? kept = https.Read();
        if (kept is not null)
        {
            var notAfter = new DateTimeOffset(kept.NotAfter.ToUniversalTime(), TimeSpan.Zero);
            certificates.Add(new OwnCertificateView(
                null,
                null,
                kept.GetCertHashString(HashAlgorithmName.SHA256),
                kept.Subject,
                new DateTimeOffset(kept.NotBefore.ToUniversalTime(), TimeSpan.Zero),
                notAfter,
                notAfter <= now));
        }

        return certificates;
    }
}
