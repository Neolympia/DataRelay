namespace DataRelay.Engine.Pieces;

// One of the engine's own certificates, the identity the PLCs trust: both
// fingerprints, since tools show one or the other, and the key type the
// protocol that keeps it keeps one certificate for.
public sealed record OwnCertificate(
    string Thumbprint,
    string Sha256,
    string Subject,
    string KeyType,
    DateTimeOffset NotBefore,
    DateTimeOffset NotAfter);
