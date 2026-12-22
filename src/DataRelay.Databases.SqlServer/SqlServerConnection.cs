using DataRelay.Engine.Pieces;

namespace DataRelay.Databases.SqlServer;

// A database on SQL Server: everything about reaching it is the connection
// string its credential holds, so its section says nothing more.
internal sealed record SqlServerConnection : DatabaseConnection;
