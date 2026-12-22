using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace DataRelay.WebStudio.Tests;

// What a company's IT would hand over for the studio: a certificate with its
// key, named for the machine. Passed once through PKCS#12, as a file loaded
// from disk would be, since Windows will not serve TLS with a key that only
// ever existed in memory. The key stays exportable because the tests write
// it back out as the files IT would hand over; Windows refuses that
// otherwise, where Linux does not ask.
public static class TestCertificates
{
    public static X509Certificate2 Company()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=datarelay.plant.example", key, HashAlgorithmName.SHA256);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        using X509Certificate2 created = request.CreateSelfSigned(now.AddDays(-1), now.AddDays(90));
        return X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pkcs12), password: null, X509KeyStorageFlags.Exportable);
    }
}
