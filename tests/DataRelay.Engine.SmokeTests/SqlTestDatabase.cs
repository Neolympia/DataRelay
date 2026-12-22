using Microsoft.Data.SqlClient;

namespace DataRelay.Engine.SmokeTests;

// Creates the database of a test fixture. CREATE DATABASE copies model under
// an exclusive lock and SQL Server gives up on that lock after 20 seconds,
// whatever the client's timeout: with every test class of every test process
// creating at once, the last in line under load fails with error 1807. So the
// creations take turns on an application lock on the server, where the wait
// is the client's to set.
internal static class SqlTestDatabase
{
    // The queue of a whole suite under load, well past what it was measured at.
    private const int WaitSeconds = 300;

    // The server's connection string for the tests. Beside the build's other
    // checks the server can take longer to answer a sign-in than the 15
    // seconds SqlClient waits. How long a connection waits is the connection
    // string's to say, not the engine's, so waiting longer here hides nothing
    // about it; a test about a wait that runs out sets its own.
    public static string Patient(string connection) =>
        new SqlConnectionStringBuilder(connection) { ConnectTimeout = WaitSeconds }.ConnectionString;

    public static async Task CreateAsync(string serverConnection, string database)
    {
        // An application lock belongs to the database it is taken in, so all
        // take it in master. It belongs to the session too, and closing a
        // connection without a pool ends the session: the turn is given back
        // even when CREATE DATABASE fails or the wait runs out.
        string connection = new SqlConnectionStringBuilder(serverConnection)
        {
            InitialCatalog = "master",
            Pooling = false,
        }.ConnectionString;

        await using var session = new SqlConnection(connection);
        await session.OpenAsync();
#pragma warning disable CA2100 // The name comes from the fixture, made from a GUID, never from outside text
        await using var command = new SqlCommand($"""
            EXEC sp_getapplock @Resource = 'DataRelayTests.CreateDatabase', @LockMode = 'Exclusive', @LockOwner = 'Session';
            CREATE DATABASE [{database}];
            """, session);
#pragma warning restore CA2100
        command.CommandTimeout = WaitSeconds;
        await command.ExecuteNonQueryAsync();
    }
}
