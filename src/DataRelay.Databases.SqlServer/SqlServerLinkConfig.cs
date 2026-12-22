namespace DataRelay.Databases.SqlServer;

// A database on SQL Server, the "sqlServer" section of a station's
// "database" part. It has no field yet: the server, the database and the
// login are all in the connection string the station's credential holds.
public sealed record SqlServerLinkConfig
{
    public const string Section = "sqlServer";
}
