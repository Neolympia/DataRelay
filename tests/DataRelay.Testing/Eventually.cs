using Xunit;

namespace DataRelay.Testing;

// For what happens on another thread: polls until the condition holds, and
// fails the test if it never does. The wait ends as soon as it holds, so a
// long limit costs a passing test nothing; a short one failed right code on
// a computer busy with the whole check, where a first exception alone can
// take seconds.
public static class Eventually
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    public static async Task TrueAsync(Func<bool> condition)
    {
        DateTime deadline = DateTime.UtcNow + Limit;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Condition not met in time.");
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }
}
