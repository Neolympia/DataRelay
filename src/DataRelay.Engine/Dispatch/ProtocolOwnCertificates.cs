namespace DataRelay.Engine.Dispatch;

// The engine's own certificates of every protocol that has some, as one
// list, each with the protocol that keeps it.
public sealed class ProtocolOwnCertificates(PlcProtocols protocols)
{
    public IReadOnlyList<ProtocolOwnCertificate> List() =>
    [
        .. protocols.All.SelectMany(running => running.OwnCertificates is { } kept
            ? kept.List().Select(own => new ProtocolOwnCertificate(running.Protocol, own))
            : []),
    ];
}
