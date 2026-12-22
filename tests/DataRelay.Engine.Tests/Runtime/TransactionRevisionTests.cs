using DataRelay.Engine.Configuration;
using DataRelay.Engine.Runtime;
using Xunit;

namespace DataRelay.Engine.Tests.Runtime;

public sealed class TransactionRevisionTests
{
    // A revision restarts exactly the transactions changed or added, keeps
    // running the ones equal by content, and names none of the ones removed.
    // Risk: editing one transaction of a hundred stalls the other ninety-nine,
    // or a changed one keeps running its old program.
    [Fact]
    public void ARevision_RestartsOnlyWhatChangedOrCame()
    {
        Station before = TestTransaction.CreateStation(TestTransaction.Create("Same"), TestTransaction.Create("Changed"), TestTransaction.Create("Removed"));
        Station after = TestTransaction.CreateStation(TestTransaction.Create("Same"), TestTransaction.Create("Changed", withOutput: false), TestTransaction.Create("Added"));

        TransactionRevision revision = TransactionRevision.Between(before, after);

        Assert.Equal(["Changed", "Added"], revision.Restarted);
        Assert.Equal(["Same"], revision.Kept);
    }

    // Every runner answers the PLC under the station's write timeout, which
    // no program carries, so a new one restarts every transaction. Risk:
    // the unchanged ones keep answering under the old timeout.
    [Fact]
    public void ANewWriteTimeout_RestartsEveryTransaction()
    {
        Station before = TestTransaction.CreateStation(TestTransaction.Create("A"), TestTransaction.Create("B"));
        Station after = before with { Timeouts = before.Timeouts with { Write = before.Timeouts.Write * 2 } };

        TransactionRevision revision = TransactionRevision.Between(before, after);

        Assert.Equal(["A", "B"], revision.Restarted);
        Assert.Empty(revision.Kept);
    }
}
