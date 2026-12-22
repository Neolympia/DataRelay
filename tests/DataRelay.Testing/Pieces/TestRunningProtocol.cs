using DataRelay.Engine.Pieces;

namespace DataRelay.Testing;

// The protocol given at work, its sessions, its certificates, its browser and
// its length probe and its knock given; what is not given it does not offer.
public sealed class TestRunningProtocol(
    IPlcProtocol protocol, IPlcSessionFactory sessions, IPlcCertificates? certificates = null, IOwnCertificates? own = null, IPlcBrowser? browser = null,
    IPlcLengthProbe? lengthProbe = null, IPlcKnock? knock = null) : IRunningProtocol
{
    public IPlcProtocol Protocol => protocol;

    public IPlcSessionFactory Sessions => sessions;

    public IPlcBrowser? Browser => browser;

    public IPlcLengthProbe? LengthProbe => lengthProbe;

    public IPlcCertificates? Certificates => certificates;

    public IOwnCertificates? OwnCertificates => own;

    public IPlcKnock? Knock => knock;
}
