using DataRelay.Engine.Pieces;

namespace DataRelay.Testing;

// The engine's own certificates of one protocol: those given.
public sealed class KeptOwnCertificates(params OwnCertificate[] certificates) : IOwnCertificates
{
    public IReadOnlyList<OwnCertificate> List() => certificates;
}
