using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Dispatch;

// One of the engine's own certificates, and the protocol a PLC trusts it for.
public sealed record ProtocolOwnCertificate(IPlcProtocol Protocol, OwnCertificate Certificate);
