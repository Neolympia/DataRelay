using DataRelay.Engine.Pieces;

namespace DataRelay.Testing;

// A database of a test provider: its section says nothing more, as SQL
// Server's does not.
public sealed record TestDatabaseConnection : DatabaseConnection;
