namespace DataRelay.Engine.Pieces;

// A PLC certificate as an operator checks it against the PLC's own panel or
// its engineering tool: both fingerprints, since tools show one or the other.
// Stations are the ones that presented it since the engine started, which is
// what tells the operator which PLC it is. RevocationListMissing says that an
// authority of its chain has no revocation list among those kept: such a PLC
// is refused even once trusted, since nobody could tell whether its authority
// has withdrawn it, until somebody puts the list in.
public sealed record PlcCertificate(
    string Thumbprint,
    string Sha256,
    string Subject,
    string Issuer,
    string? ApplicationUri,
    DateTimeOffset NotBefore,
    DateTimeOffset NotAfter,
    CertificateStanding Standing,
    bool RevocationListMissing,
    IReadOnlyList<string> Stations);
