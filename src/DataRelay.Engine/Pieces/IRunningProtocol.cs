namespace DataRelay.Engine.Pieces;

// A protocol at work, once the engine has prepared it: the session every
// station needs, and what the protocol may offer beside it. One that cannot
// browse a PLC, find a text's length, keep certificates or tell whether it
// answers at an address, leaves them null.
// It is not the protocol of the catalog, which validation asks with no engine
// running: it points back to that very piece, never to a name.
public interface IRunningProtocol
{
    IPlcProtocol Protocol { get; }

    IPlcSessionFactory Sessions { get; }

    IPlcBrowser? Browser { get; }

    IPlcLengthProbe? LengthProbe { get; }

    IPlcCertificates? Certificates { get; }

    IOwnCertificates? OwnCertificates { get; }

    IPlcKnock? Knock { get; }
}
