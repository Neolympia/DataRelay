namespace DataRelay.Engine.Pieces;

// A kept connection told back in its parts. HoldsMore says the parts are not
// all of it, so a connection filled in again from them would lose something.
public sealed record ConnectionReading(ConnectionParts Parts, bool HoldsMore);
