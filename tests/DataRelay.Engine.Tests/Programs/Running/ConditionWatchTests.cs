using DataRelay.Contracts;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Programs;
using DataRelay.Engine.Programs.Running;
using Xunit;

namespace DataRelay.Engine.Tests.Programs.Running;

// The start condition as the runner sees it: a stream of tag notifications,
// and the one question of whether this one starts a run.
public sealed class ConditionWatchTests
{
    private static readonly PlcTag Trigger = new("Line/Trigger", TestTypes.Small, null);
    private static readonly PlcTag Ready = new("Line/Ready", TestTypes.Flag, null);
    private static readonly PlcTag Bit = new("Line/Bit", TestTypes.Flag, null);

    private static readonly PlcTag Day = new("Line/Day", TestTypes.Day, null);

    // A value its tag's type does not admit, as a date past the type's last
    // day the protocol still carries, stops the evaluation with
    // ValueNotConvertible whatever the condition, and is then watched as
    // unknown: the next value the type admits is a change, even the one held
    // before. Tried with a NotEqual compare that such a value would make
    // true, and with a change event back to the value before it. Risk: a
    // run started as if the PLC asked for it, on a date its own instructions
    // misread, or a condition silently false.
    [Fact]
    public void AValueTheTypeDoesNotAdmit_StopsTheEvaluation_AndIsWatchedAsUnknown()
    {
        var day = new DateTime(2026, 1, 1);
        var beyond = new DateTime(2100, 1, 1);
        var compare = new ConditionWatch(new Compare(Day, ComparisonOperator.NotEqual, day));
        var change = new ConditionWatch(new Edge(Day, EventKind.Changed));
        compare.Observe(Day.Address, day, isFirst: true);
        change.Observe(Day.Address, day, isFirst: true);

        TransactionException ex = Assert.Throws<TransactionException>(() => compare.Observe(Day.Address, beyond, isFirst: false));
        Assert.Throws<TransactionException>(() => change.Observe(Day.Address, beyond, isFirst: false));

        Assert.Equal(ErrorCode.ValueNotConvertible, ex.Error.Code);
        Assert.True(compare.Observe(Day.Address, day.AddDays(1), isFirst: false));
        Assert.True(change.Observe(Day.Address, day, isFirst: false));
    }

    private static readonly Condition TriggerIsOne = new Compare(Trigger, ComparisonOperator.Equal, (short)1);
    private static readonly Condition ReadyIsTrue = new Compare(Ready, ComparisonOperator.Equal, true);

    // A condition of several states starts a run when the combination turns
    // true, not while it stays true: once when the last state joins, and
    // again only after the combination has failed and held anew. Starting on
    // every notification that leaves it true would run one request many
    // times.
    [Fact]
    public void TwoStates_StartOnce_WhenBothHold_AndAgainOnlyAfterFailing()
    {
        var watch = new ConditionWatch(new AllOf([TriggerIsOne, ReadyIsTrue]));
        Baseline(watch, (Trigger, (short)0), (Ready, false));

        Assert.False(watch.Observe(Trigger.Address, (short)1, false));
        Assert.True(watch.Observe(Ready.Address, true, false));
        Assert.False(watch.Observe(Ready.Address, true, false));
        Assert.False(watch.Observe(Trigger.Address, (short)0, false));
        Assert.True(watch.Observe(Trigger.Address, (short)1, false));
    }

    // An event lasts one notification: a rising edge while Ready holds
    // starts a run, and every later edge starts another.
    [Fact]
    public void Edge_AndAState_StartAtEveryEdgeWhileTheStateHolds()
    {
        var watch = new ConditionWatch(new AllOf([new Edge(Bit, EventKind.RisingEdge), ReadyIsTrue]));
        Baseline(watch, (Bit, false), (Ready, true));

        Assert.True(watch.Observe(Bit.Address, true, false));
        Assert.False(watch.Observe(Ready.Address, true, false));
        Assert.False(watch.Observe(Bit.Address, false, false));
        Assert.True(watch.Observe(Bit.Address, true, false));
        Assert.False(watch.Observe(Ready.Address, false, false));
        Assert.False(watch.Observe(Bit.Address, false, false));
        Assert.False(watch.Observe(Bit.Address, true, false));
    }

    // An "any" condition becomes true when its first state holds, and that is
    // the only start: a second state joining while the combination is already
    // true is no new request. Starting again would make a run twice for one
    // request.
    [Fact]
    public void EitherState_StartsWhenTheFirstHolds_NotWhenTheSecondJoins()
    {
        var watch = new ConditionWatch(new AnyOf([TriggerIsOne, ReadyIsTrue]));
        Baseline(watch, (Trigger, (short)0), (Ready, false));

        Assert.True(watch.Observe(Ready.Address, true, false));
        Assert.False(watch.Observe(Trigger.Address, (short)1, false));
    }

    // A negation holds exactly when what it negates stops holding, and that
    // change starts a run like any other condition becoming true; a
    // negation that never fired would make "start when X is off" impossible
    // to write.
    [Fact]
    public void Not_StartsWhenWhatItNegatesStopsHolding()
    {
        var watch = new ConditionWatch(new NotOf(ReadyIsTrue));
        Baseline(watch, (Ready, true));

        Assert.True(watch.Observe(Ready.Address, false, false));
    }

    // A comparison on a tag that cannot be read is unknown, and so is its
    // negation, at the first value heard and later: no run starts on it, and
    // one the unknown does not decide, as the other side of an OR, starts as
    // ever. Risk: a run started past an interlock nobody can read, since NOT
    // made true of a value taken for false.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ATagThatCannotBeRead_IsNotTrueUnderANot(bool fromTheStart)
    {
        var both = new ConditionWatch(new AllOf([TriggerIsOne, new NotOf(ReadyIsTrue)]));
        var either = new ConditionWatch(new AnyOf([TriggerIsOne, new NotOf(ReadyIsTrue)]));
        foreach (ConditionWatch watch in new[] { both, either })
        {
            Baseline(watch, (Trigger, (short)0), (Ready, true));
            Assert.False(watch.Observe(Ready.Address, null, fromTheStart));
        }

        Assert.False(both.Observe(Trigger.Address, (short)1, false));
        Assert.True(either.Observe(Trigger.Address, (short)1, false));
    }

    // While a tag cannot be read, what was last known of the condition
    // stands: true before and after is the request already served, and starts
    // nothing; false before and true after is one raised meanwhile, and
    // starts. Risk: every loss of a tag for an instant running again a
    // request already answered, or swallowing one the PLC still waits on.
    [Theory]
    [InlineData(1, false)]
    [InlineData(0, true)]
    public void WhenATagIsReadAgain_OnlyARequestNotYetServedStarts(short before, bool starts)
    {
        var watch = new ConditionWatch(new AllOf([TriggerIsOne, new NotOf(ReadyIsTrue)]));
        Baseline(watch, (Trigger, before), (Ready, false));

        Assert.False(watch.Observe(Ready.Address, null, false));
        Assert.False(watch.Observe(Trigger.Address, (short)1, false));

        Assert.Equal(starts, watch.Observe(Ready.Address, false, false));
    }

    // A condition never known to be false starts nothing on coming true: a
    // tag that could not be read when watching began, and then reads true,
    // may be a request already served, as after any restart. Risk: a run
    // made twice for one request at a start that finds a tag unreadable.
    [Fact]
    public void AConditionUnknownWhenWatchingBegins_StartsOnlyAfterItWasFalse()
    {
        var watch = new ConditionWatch(TriggerIsOne);

        Assert.False(watch.Observe(Trigger.Address, null, true));
        Assert.False(watch.Observe(Trigger.Address, (short)1, false));
        Assert.False(watch.Observe(Trigger.Address, (short)0, false));
        Assert.True(watch.Observe(Trigger.Address, (short)1, false));
    }

    // After a restart a condition already true may be a request already
    // served: what the subscriptions deliver first is only the baseline, and
    // every reading that keeps it true after that starts nothing either,
    // however many arrive; only a fall and a new rise is a request.
    [Fact]
    public void AConditionAlreadyTrueWhenWatchingBegins_StartsNothing()
    {
        var watch = new ConditionWatch(TriggerIsOne);

        Assert.False(watch.Observe(Trigger.Address, (short)1, true));
        Assert.False(watch.Observe(Trigger.Address, (short)1, false));
        Assert.False(watch.Observe(Trigger.Address, (short)1, false));
        Assert.False(watch.Observe(Trigger.Address, (short)1, false));
        Assert.False(watch.Observe(Trigger.Address, (short)0, false));
        Assert.True(watch.Observe(Trigger.Address, (short)1, false));
    }

    // A change event starts a run at every new value but never at the first
    // one seen, which is only the baseline: after a restart the value already
    // there is not a change. Repeating the same value is no change either, or
    // a chatty PLC would start runs for nothing. New values straight after
    // one another start one run each, since a server sends only changes
    // and nothing comes between them.
    [Fact]
    public void Change_StartsOnEveryNewValue_ButNotOnTheFirstOne()
    {
        var watch = new ConditionWatch(new Edge(Trigger, EventKind.Changed));

        Assert.False(watch.Observe(Trigger.Address, (short)3, true));
        Assert.True(watch.Observe(Trigger.Address, (short)4, false));
        Assert.False(watch.Observe(Trigger.Address, (short)4, false));
        Assert.True(watch.Observe(Trigger.Address, (short)5, false));
        Assert.True(watch.Observe(Trigger.Address, (short)6, false));
        Assert.True(watch.Observe(Trigger.Address, (short)7, false));
    }

    // A numeric comparison starts a run when the value crosses into the
    // condition and not again while it stays across, so one crossing is one
    // run however many readings follow.
    [Fact]
    public void Threshold_OnANumber_StartsWhenCrossed()
    {
        var watch = new ConditionWatch(new Compare(Trigger, ComparisonOperator.GreaterOrEqual, (short)10));
        Baseline(watch, (Trigger, (short)0));

        Assert.False(watch.Observe(Trigger.Address, (short)9, false));
        Assert.True(watch.Observe(Trigger.Address, (short)10, false));
        Assert.False(watch.Observe(Trigger.Address, (short)12, false));
    }

    // Each comparison starts a run exactly when the value becomes such that
    // it holds, its own bound included or left out as its name says. An
    // operator read as its neighbour would start the line one unit too early,
    // too late or the wrong way round.
    [Theory]
    [InlineData(ComparisonOperator.Equal, 9, 10, true)]
    [InlineData(ComparisonOperator.Equal, 10, 11, false)]
    [InlineData(ComparisonOperator.NotEqual, 10, 11, true)]
    [InlineData(ComparisonOperator.NotEqual, 11, 10, false)]
    [InlineData(ComparisonOperator.Greater, 10, 11, true)]
    [InlineData(ComparisonOperator.Greater, 9, 10, false)]
    [InlineData(ComparisonOperator.Greater, 10, 9, false)]
    [InlineData(ComparisonOperator.Less, 10, 9, true)]
    [InlineData(ComparisonOperator.Less, 11, 10, false)]
    [InlineData(ComparisonOperator.Less, 10, 11, false)]
    [InlineData(ComparisonOperator.GreaterOrEqual, 9, 10, true)]
    [InlineData(ComparisonOperator.GreaterOrEqual, 10, 9, false)]
    [InlineData(ComparisonOperator.LessOrEqual, 11, 10, true)]
    [InlineData(ComparisonOperator.LessOrEqual, 11, 9, true)]
    [InlineData(ComparisonOperator.LessOrEqual, 10, 11, false)]
    public void AComparison_StartsWhenItComesToHold(ComparisonOperator comparison, short from, short to, bool starts)
    {
        var watch = new ConditionWatch(new Compare(Trigger, comparison, (short)10));
        Baseline(watch, (Trigger, from));

        Assert.Equal(starts, watch.Observe(Trigger.Address, to, false));
    }

    // An edge is one change of one bit in its own direction: the other
    // direction, the same value again, and a value come back after being
    // unknown are none. An edge seen where there is none would run a request
    // nobody made.
    [Theory]
    [InlineData(EventKind.RisingEdge, false, true, true)]
    [InlineData(EventKind.RisingEdge, true, false, false)]
    [InlineData(EventKind.RisingEdge, false, false, false)]
    [InlineData(EventKind.RisingEdge, true, true, false)]
    [InlineData(EventKind.RisingEdge, null, true, false)]
    [InlineData(EventKind.FallingEdge, true, false, true)]
    [InlineData(EventKind.FallingEdge, false, true, false)]
    [InlineData(EventKind.FallingEdge, false, false, false)]
    [InlineData(EventKind.FallingEdge, true, true, false)]
    [InlineData(EventKind.FallingEdge, null, false, false)]
    public void AnEdge_IsAChangeInItsOwnDirection(EventKind kind, bool? from, bool to, bool starts)
    {
        var watch = new ConditionWatch(new Edge(Bit, kind));
        Assert.False(watch.Observe(Bit.Address, from, isFirst: true));

        Assert.Equal(starts, watch.Observe(Bit.Address, to, isFirst: false));
    }

    // A value that cannot be ordered against the configured one, being of
    // another type, stops the evaluation with TriggerValueIncomparable. Taken
    // for a false, a PLC that answers with another width than declared would
    // leave the transaction waiting for ever with nothing to explain it.
    [Fact]
    public void AValueOfAnotherType_CannotBeOrdered()
    {
        TransactionException ex = Assert.Throws<TransactionException>(() => PlcComparison.Compare(5, (short)10));

        Assert.Equal(ErrorCode.TriggerValueIncomparable, ex.Error.Code);
        Assert.Equal(ErrorCode.TriggerValueIncomparable, Assert.Throws<TransactionException>(() => PlcComparison.Compare(null, (short)10)).Error.Code);
    }

    // A tag that several blocks of the condition name is watched once, in
    // order of first mention: a subscription per mention would load the PLC
    // and deliver the same value several times.
    [Fact]
    public void ATagNamedTwice_IsWatchedOnce()
    {
        var watch = new ConditionWatch(new AnyOf([TriggerIsOne, new Compare(Trigger, ComparisonOperator.Greater, (short)5), ReadyIsTrue]));

        Assert.Equal([Trigger.Address, Ready.Address], watch.Tags.Select(tag => tag.Address));
    }

    private static void Baseline(ConditionWatch watch, params (PlcTag Tag, object Value)[] values)
    {
        foreach ((PlcTag tag, object value) in values)
        {
            Assert.False(watch.Observe(tag.Address, value, true));
        }
    }
}
