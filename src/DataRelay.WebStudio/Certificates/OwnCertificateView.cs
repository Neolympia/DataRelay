namespace DataRelay.WebStudio.Certificates;

// One certificate of DataRelay's own identity, as the page lists it. The
// SHA-256 fingerprint is the one both a browser and the PLC's tools can show.
// Protocol is the label of the one a PLC trusts the certificate for, the key
// of its text on the page, and KeyType the key type it keeps one certificate
// for; both null for the HTTPS certificate browsers see.
public sealed record OwnCertificateView(
    string? Protocol,
    string? KeyType,
    string Sha256,
    string Subject,
    DateTimeOffset NotBefore,
    DateTimeOffset NotAfter,
    bool Expired);
