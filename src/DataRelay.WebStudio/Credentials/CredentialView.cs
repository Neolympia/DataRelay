using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;

namespace DataRelay.WebStudio.Credentials;

// What the page knows of a credential, and never its password. Provider is the
// one it was set for and Connection what it connects to, both null unless it
// is kept and reads. Stations are those whose saved file names it, running or
// not.
public sealed record CredentialView(string Name, SealedState State, string? Provider, ConnectionReading? Connection, IReadOnlyList<string> Stations);
