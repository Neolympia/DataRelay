using System.Net;

namespace DataRelay.Engine.Search;

// The address a search asked last and the probe or protocol it asked
// through, by its name.
public sealed record SearchAttempt(IPAddress Address, string Piece);
