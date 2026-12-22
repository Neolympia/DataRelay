using System.Security.Cryptography.X509Certificates;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Certificates;

namespace DataRelay.WebStudio.Hosting;

// The studio's own HTTPS certificate in the data folder. While the plant's
// certificate is in use, the one DataRelay made earlier and left in the folder
// is not read: listing a certificate nobody sees would only confuse. password
// is drawn from the data key it opens under.
public sealed class OwnHttpsCertificateFile(string dataDirectory, bool plantProvides, Secret password) : IOwnHttpsCertificate
{
    private readonly string _file = SelfSignedCertificate.FileIn(dataDirectory);

    public X509Certificate2? Read() => plantProvides ? null : SelfSignedCertificate.ReadKept(_file, password);
}
