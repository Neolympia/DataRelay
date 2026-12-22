namespace DataRelay.WebStudio.Stations;

// Whether the editor's panel can open a station's PLC.
public enum PlcState
{
    Reachable,
    Unreachable,

    // The saved file does not say how to reach the PLC: no protocol, no
    // controller, or a link its protocol does not accept.
    NoLink,

    // The file says how to reach the PLC, but its protocol cannot browse it.
    NotBrowsable
}
