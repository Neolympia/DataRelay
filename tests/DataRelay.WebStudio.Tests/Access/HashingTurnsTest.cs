using DataRelay.WebStudio.Access;
using Xunit;

namespace DataRelay.WebStudio.Tests.Access;

public sealed class HashingTurnsTest
{
    // No more passwords are checked at once than there are turns, however
    // many ask, and every one of them is checked in the end, also after one
    // that failed. Risk: a flood of sign-ins, each for another name, taking
    // every processor from the runs.
    [Fact]
    public async Task NoMoreThanTheTurns_CheckAtOnce_AndAllAreChecked()
    {
        using var turns = new HashingTurns(2);
        int now = 0;
        int most = 0;
        int done = 0;
        int Check()
        {
            int running = Interlocked.Increment(ref now);
            InterlockedMax(ref most, running);
            Thread.Sleep(50);
            Interlocked.Decrement(ref now);
            return Interlocked.Increment(ref done);
        }

        CancellationToken ct = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<InvalidOperationException>(() => turns.RunAsync<int>(() => throw new InvalidOperationException(), ct));
        // A thread each, so that all ask at once however busy the pool is.
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Factory.StartNew(
            () => turns.RunAsync(Check, ct), ct, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap()));

        Assert.Equal(8, done);
        Assert.InRange(most, 1, 2);
    }

    private static void InterlockedMax(ref int most, int seen)
    {
        int held = Volatile.Read(ref most);
        while (seen > held && Interlocked.CompareExchange(ref most, seen, held) != held)
        {
            held = Volatile.Read(ref most);
        }
    }
}
