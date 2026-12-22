using Xunit;

namespace DataRelay.Databases.SqlServer.Tests;

public sealed class SqlCancellationTests
{
    // SqlClient reports a cancelled call as an InvalidOperationException now
    // and then, so that exception counts as a cancellation only while the
    // caller's token asks for one, and an exception SqlClient does not throw
    // for a cancellation never does. Risk: a database that said no taken for
    // the caller's timeout and retried silently, or a real cancellation
    // reported as a fault.
    [Fact]
    public void AnInvalidOperation_IsACancellationOnlyWhileTheTokenIsCancelled()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.True(SqlCancellation.Is(new InvalidOperationException("Operation cancelled by user"), cancelled.Token));
        Assert.False(SqlCancellation.Is(new InvalidOperationException("Operation cancelled by user"), CancellationToken.None));
        Assert.False(SqlCancellation.Is(new IOException(), cancelled.Token));
    }
}
