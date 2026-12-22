using Microsoft.Extensions.Logging;

namespace DataRelay.Engine.Pieces;

// What the engine's start hands a protocol to prepare with: the folder that
// is its alone, where it keeps its files, what it may draw from the data key
// to protect them, its bridges, one for each controller it speaks to, and
// the logging of the start, before any host is built.
public sealed record ProtocolStart(string Folder, IPieceSecrets Secrets, IReadOnlyList<IBridge> Bridges, ILoggerFactory Logging);
