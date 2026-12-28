namespace DataRelay.Engine.Pieces;

// A kept connection told back in its parts. StandbyServer is the one it goes
// to when the first does not answer, null for none. HoldsMore says the parts
// are not all of it, a standby server included, so a connection filled in
// again from them would lose something.
public sealed record ConnectionReading(ConnectionParts Parts, bool HoldsMore, string? StandbyServer = null);
