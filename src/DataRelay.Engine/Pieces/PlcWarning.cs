namespace DataRelay.Engine.Pieces;

// Something a session tells about its PLC while working, for whoever looks
// after the station: Code is the key of its text on the page, one the piece
// that raises it lists among its codes, and Values fill the text in.
public sealed record PlcWarning(string Code, IReadOnlyDictionary<string, object> Values);
