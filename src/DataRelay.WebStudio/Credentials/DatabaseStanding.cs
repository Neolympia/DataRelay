using DataRelay.Engine.Pieces;

namespace DataRelay.WebStudio.Credentials;

// How the database of the credential named stood when last asked. Detail is
// the database driver's message, null when it opened or did not answer in time.
public sealed record DatabaseStanding(string Name, ConnectionStanding Standing, string? Detail, DateTimeOffset CheckedAt);
