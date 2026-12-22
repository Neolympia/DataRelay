namespace DataRelay.Engine.Programs;

// Where a procedure input takes its value from: a datum with its type, a
// fixed value or a whole packet. A datum without its type is no input, so
// one cannot reach the run that sends it.
public interface IInputSource;

// A datum on its way into a procedure parameter, with its type and size.
public sealed record FromTypedData(string Name, DatumShape Shape) : IInputSource;

// A whole packet: its values as one JSON object.
public sealed record FromPacket(string Name) : IInputSource;
