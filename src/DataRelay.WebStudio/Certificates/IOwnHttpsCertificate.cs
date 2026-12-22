using System.Security.Cryptography.X509Certificates;

namespace DataRelay.WebStudio.Certificates;

// The HTTPS certificate DataRelay made for itself, as the hosting keeps it.
// A certificate the plant provided is not DataRelay's own, and is never one
// of these.
public interface IOwnHttpsCertificate
{
    // The one kept on disk, even while the studio does not listen on the
    // network, or null when there is none; the caller disposes it.
    X509Certificate2? Read();
}
