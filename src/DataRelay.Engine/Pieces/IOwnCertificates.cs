namespace DataRelay.Engine.Pieces;

// The engine's own identity over one protocol, as the certificates page
// shows it to whoever has a PLC trust it.
public interface IOwnCertificates
{
    IReadOnlyList<OwnCertificate> List();
}
