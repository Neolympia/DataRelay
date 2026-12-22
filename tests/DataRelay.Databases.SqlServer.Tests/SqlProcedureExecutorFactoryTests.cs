using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DataRelay.Databases.SqlServer.Tests;

public sealed class SqlProcedureExecutorFactoryTests
{
    // An executor is current while the connection string is the one it was
    // made with, and stops being so when the value changes; both tried. A
    // change missed would leave a station on a database nobody checked.
    [Fact]
    public void AnExecutor_IsCurrentWhileItsValueStands()
    {
        var factory = new SqlProcedureExecutorFactory(NullLoggerFactory.Instance);

        IProcedureExecutor executor = factory.Create(new Secret("Server=one"));

        Assert.True(factory.IsCurrent(executor, new Secret("Server=one")));
        Assert.False(factory.IsCurrent(executor, new Secret("Server=two")));
    }
}
