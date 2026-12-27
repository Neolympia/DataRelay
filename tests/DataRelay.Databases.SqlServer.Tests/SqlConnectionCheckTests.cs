using DataRelay.Engine.Secrets;
using Microsoft.Data.SqlClient;
using Xunit;

namespace DataRelay.Databases.SqlServer.Tests;

public sealed class SqlConnectionCheckTests
{
    // Asking whether a database answers takes one try of five seconds at
    // most, out of the pool, whatever the connection string says, with no
    // time limit too; a shorter time stays. Risk: a connection typed with a
    // long time or many retries keeping the driver busy after the answer was
    // given up, until nobody else's database can be asked.
    [Theory]
    [InlineData("Connect Timeout=600;Connect Retry Count=200", 5)]
    [InlineData("Connect Timeout=0", 5)]
    [InlineData("Connect Timeout=2", 2)]
    [InlineData("", 5)]
    public void AskingADatabase_IsOneShortTry(string typed, int seconds)
    {
        SqlConnectionStringBuilder tried = SqlConnectionCheck.Tried(new Secret("Server=sql01;Database=Plant;" + typed));

        Assert.Equal((seconds, 0, false), (tried.ConnectTimeout, tried.ConnectRetryCount, tried.Pooling));
    }
}
