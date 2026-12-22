using Xunit;

namespace DataRelay.Protocols.OpcUa.Tests;

public sealed class SubscriptionCountsTests
{
    // Whatever publishing interval the server grants, the counts sent to it
    // make a keep-alive of one second and a lifetime of ten, rounded up to a
    // whole number of intervals. Counts fixed for one interval would, on a
    // server granting 10 ms, let the subscription die after a second without
    // a collection and send a keep-alive a hundred times a second.
    [Theory]
    [InlineData(10, 100u, 1000u)]
    [InlineData(50, 20u, 200u)]
    [InlineData(100, 10u, 100u)]
    [InlineData(200, 5u, 50u)]
    [InlineData(250, 4u, 40u)]
    [InlineData(300, 4u, 34u)]
    [InlineData(1000, 1u, 10u)]
    public void For_AnyGrantedInterval_KeepsOneSecondAndTenSeconds(double grantedMs, uint keepAlive, uint lifetime)
    {
        Assert.Equal(new SubscriptionCounts(keepAlive, lifetime), SubscriptionCounts.For(grantedMs));
    }

    // An interval longer than the times asked for still gets one keep-alive
    // and a lifetime of three keep-alives or more, the least OPC UA accepts: a
    // count of zero is refused or replaced by the server's own default. An
    // interval that is not positive, which no server may grant, counts as
    // one millisecond instead of dividing by zero.
    [Theory]
    [InlineData(5000, 1u, 3u)]
    [InlineData(20000, 1u, 3u)]
    [InlineData(0, 1000u, 10000u)]
    [InlineData(-1, 1000u, 10000u)]
    public void For_AnIntervalOutsideTheTimes_StaysWithinWhatOpcUaAccepts(double grantedMs, uint keepAlive, uint lifetime)
    {
        Assert.Equal(new SubscriptionCounts(keepAlive, lifetime), SubscriptionCounts.For(grantedMs));
    }
}
