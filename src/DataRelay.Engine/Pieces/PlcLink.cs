namespace DataRelay.Engine.Pieces;

// How a station reaches its PLC, and nothing else of it: enough to open a
// session, which reads the PLC as its kind of controller lays it out, over
// the protocol whose connection it is. The editor browses the PLC of a
// station whose transactions may still be half written, so this is
// validated on its own.
public sealed record PlcLink(string StationName, IController Controller, IPlcProtocol Protocol, PlcConnection Connection);
