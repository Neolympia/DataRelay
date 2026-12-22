using System.Net;
using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Search;

// A protocol's server that answered a device's address, the protocol by its
// name, with what it answered.
public sealed record PlcAnswer(string Protocol, IPAddress Address, KnockAnswer Answer);
