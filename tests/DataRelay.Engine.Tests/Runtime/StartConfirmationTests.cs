using DataRelay.Contracts;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Observability;
using DataRelay.Engine.Runtime;
using Xunit;
using static DataRelay.Testing.TestProgram;

namespace DataRelay.Engine.Tests.Runtime;

// A start on a condition of more than one tag, confirmed by reading the tags
// again before anything is done for it. Set changes a tag without telling the
// watch, as a PLC whose server has not sampled it yet; Raise tells it.
public sealed class StartConfirmationTests : IDisposable
{
    private static readonly string InterlockAddress = Address("Interlock");

    private readonly FakePlcSession _plc = new();
    private readonly FakeProcedureExecutor _executor = new();
    private readonly SemaphoreSlim _gate = new(4);
    private readonly RecordingLogger _log = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public StartConfirmationTests()
    {
        _plc.Set(TriggerAddress, (short)0);
        _plc.Set(InterlockAddress, false);
        _plc.Set(InputAddress, 5);
    }

    public void Dispose()
    {
        _gate.Dispose();
        _executor.Started.Dispose();
    }

    // A start is served only if its condition still holds when its tags are
    // read again. An S7-1500 samples each tag on its own, in the middle of its
    // scan, so a trigger can be heard before the interlock closed just ahead of
    // it. Refused, the start leaves no trace on the PLC. Risk: a procedure run
    // past a closed interlock.
    [Fact]
    public async Task AnInterlockClosedButNotHeardYet_StartsNothing_AndWritesNothing()
    {
        await using ProgramRunner runner = await ArmAsync(Interlocked());

        _plc.Set(InterlockAddress, true);
        _plc.Raise(TriggerAddress, (short)1);
        await Eventually.TrueAsync(() => _log.Messages.Any(message => message.Contains("not confirmed", StringComparison.Ordinal)));
        _plc.Raise(InterlockAddress, true);
        await runner.DrainAsync();

        Assert.Empty(_executor.Calls);
        Assert.Empty(_plc.Writes);
    }

    // A short first READ travels in the request that confirms the start, and is
    // not asked for again. Risk: every run of a condition with an interlock a
    // round trip slower.
    [Fact]
    public async Task AConfirmedStart_ReadsTheFirstBlockInTheSameRequest()
    {
        _executor.Outputs = [7];
        await using ProgramRunner runner = await ArmAsync(Interlocked());

        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        Assert.Equal([TriggerAddress, InterlockAddress, InputAddress], Assert.Single(_plc.ReadLists).Select(tag => tag.Address));
        Assert.Equal([5], Assert.Single(_executor.Calls));
        AssertAnswer(succeeded: true, ErrorCode.None);
    }

    // Before a long first READ the start is confirmed on its own and the last
    // answer cleared, so the PLC does not see that answer for as long as the
    // READ lasts. Tried with more tags than go along and with a few long arrays.
    // Risk: a PLC that raised the trigger taking the old Done, seen for
    // hundreds of milliseconds, for the answer to the new request.
    [Theory]
    [InlineData(101, 1)]
    [InlineData(6, 1000)]
    public async Task ALongFirstRead_FindsTheLastAnswerAlreadyCleared(int tags, int elements)
    {
        List<int> writesBefore = [];
        _plc.ReadHold = _ =>
        {
            writesBefore.Add(_plc.Writes.Count);
            return Task.CompletedTask;
        };
        List<ReadTagConfig> read =
            [.. Enumerable.Range(0, tags).Select(i => new ReadTagConfig($"V{i}", Address($"V{i}"), "Count", Elements: elements > 1 ? elements : null))];
        await using ProgramRunner runner = await ArmAsync(Interlocked() with { Steps = [new StepConfig(Read: new ReadStepConfig("Many", read))] });

        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        Assert.Equal([2, tags], _plc.ReadLists.Select(list => list.Count));
        Assert.Equal([0, 1], writesBefore);
    }

    // A start not confirmed supersedes nothing: the run in flight goes on and
    // answers. Risk: a request the PLC never made taking the answer away from
    // the one it did.
    [Fact]
    public async Task ARefusedStart_LeavesTheRunInFlightAlone()
    {
        _executor.Delay = TimeSpan.FromMilliseconds(400);
        await using ProgramRunner runner = await ArmAsync(Interlocked());
        _plc.Raise(TriggerAddress, (short)1);
        await _executor.Started.WaitAsync(Ct);

        _plc.Raise(TriggerAddress, (short)0);
        _plc.Set(InterlockAddress, true);
        _plc.Raise(TriggerAddress, (short)1);
        _plc.Raise(InterlockAddress, true);
        await runner.DrainAsync();

        Assert.Single(_executor.Calls);
        AssertAnswer(succeeded: true, ErrorCode.None);
    }

    // A confirmed start that supersedes a run reads its blocks only once that
    // run is over: what the older one still writes is what the newer has to
    // read. Tried with a tag changed while the older procedure runs. Risk: a
    // run working on values its predecessor was about to replace.
    [Fact]
    public async Task AStartDuringARun_ReadsItsBlocksOnlyOnceThatRunIsOver()
    {
        _executor.Delay = TimeSpan.FromMilliseconds(400);
        await using ProgramRunner runner = await ArmAsync(Interlocked());
        _plc.Raise(TriggerAddress, (short)1);
        await _executor.Started.WaitAsync(Ct);

        _plc.Raise(TriggerAddress, (short)0);
        _plc.Raise(TriggerAddress, (short)1);
        await Eventually.TrueAsync(() => _plc.ReadLists.Count == 2);
        _plc.Set(InputAddress, 6);
        await runner.DrainAsync();

        Assert.Equal([[5], [6]], _executor.Calls);
        Assert.Equal(1, _executor.MaxConcurrent);
    }

    // An event is confirmed as it was heard, since it cannot be read again: a
    // pulse already over when the tags are read still starts its run, provided
    // the tags compared beside it hold. Risk: short pulses, seen by the
    // server, lost by the confirmation.
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public async Task APulseAlreadyOver_StartsIfTheRestHolds(bool interlock, int runs)
    {
        string pulse = Address("Pulse");
        _plc.Set(pulse, false);
        await using ProgramRunner runner = await ArmAsync(Standard() with
        {
            Start = new ConditionConfig(All: [new ConditionConfig(Event: new EventConfig(new TagConfig(pulse, "Flag"), EventKind.RisingEdge)), Open()])
        });

        // The read is let go only once the pulse is over.
        using var over = new SemaphoreSlim(0);
        _plc.ReadHold = ct => over.WaitAsync(ct);
        _plc.Set(InterlockAddress, interlock);
        _plc.Raise(pulse, true);
        await Eventually.TrueAsync(() => _plc.ReadLists.Count == 1);
        _plc.Raise(pulse, false);
        over.Release(10);
        await runner.DrainAsync();

        Assert.Equal(runs, _executor.Calls.Count);
    }

    // A refused start whose condition comes true again without the watch having
    // heard it false is served, once: the PLC reports nothing more, since every
    // tag holds what it last told. Risk: a request left without an answer until
    // the PLC gives up.
    [Fact]
    public async Task AnInterlockOpenedAgainUnheard_StartsOneRun()
    {
        await using ProgramRunner runner = await ArmAsync(Interlocked());

        _plc.Set(InterlockAddress, true);
        _plc.Raise(TriggerAddress, (short)1);
        await Eventually.TrueAsync(() => _log.Messages.Any(message => message.Contains("not confirmed", StringComparison.Ordinal)));
        _plc.Set(InterlockAddress, false);
        await runner.DrainAsync();

        Assert.Single(_executor.Calls);
        AssertAnswer(succeeded: true, ErrorCode.None);
    }

    // A refused start whose interlock is then heard closing and opening is one
    // request and one run, started when it opens. Risk: the same request
    // served twice, by what is heard and by the condition read again.
    [Fact]
    public async Task AnInterlockHeardClosingAndOpening_StartsOneRun()
    {
        await using ProgramRunner runner = await ArmAsync(Interlocked());

        _plc.Set(InterlockAddress, true);
        _plc.Raise(TriggerAddress, (short)1);
        await Eventually.TrueAsync(() => _log.Messages.Any(message => message.Contains("not confirmed", StringComparison.Ordinal)));
        _plc.Raise(InterlockAddress, true);
        _plc.Raise(InterlockAddress, false);
        await runner.DrainAsync();
        await Task.Delay(TimeSpan.FromMilliseconds(1200), Ct);
        await runner.DrainAsync();

        Assert.Single(_executor.Calls);
    }

    // Stopping does not wait for a start still being confirmed, and nothing
    // runs for it afterwards: it is not a run yet, and is left to the PLC's
    // timeout as any start that comes during the stop. Risk: a stop held up by
    // a PLC slow to answer, or a run begun against a station being replaced.
    [Fact]
    public async Task Stopping_WhileAStartIsConfirmed_StartsNothing()
    {
        _plc.ReadHold = ct => Task.Delay(Timeout.Infinite, ct);
        ProgramRunner runner = await ArmAsync(Interlocked());
        _plc.Raise(TriggerAddress, (short)1);
        await Eventually.TrueAsync(() => _plc.ReadLists.Count == 1);

        await runner.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(1), Ct);

        Assert.Empty(_executor.Calls);
        Assert.Empty(_plc.Writes);
    }

    // Two starts in a row are one confirmation at a time and one run, the
    // newest's. Tried with the first held at its read. Risk: a run for a
    // request already replaced.
    [Fact]
    public async Task AnotherStart_WhileOneIsConfirmed_TakesItsPlace()
    {
        _plc.ReadHold = ct => Task.Delay(Timeout.Infinite, ct);
        await using ProgramRunner runner = await ArmAsync(Interlocked());
        _plc.Raise(TriggerAddress, (short)1);
        await Eventually.TrueAsync(() => _plc.ReadLists.Count == 1);

        _plc.ReadHold = null;
        _plc.Raise(TriggerAddress, (short)0);
        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        Assert.Single(_executor.Calls);
        AssertAnswer(succeeded: true, ErrorCode.None);
    }

    // A start whose tags cannot be read again is answered with that error and
    // runs nothing: it is not known to hold, and the operator has to find out.
    // Risk: a procedure run on a condition nobody could confirm, or a PLC left
    // waiting without a reason.
    [Fact]
    public async Task AConfirmationThatFails_IsAnsweredWithItsError()
    {
        _plc.ReadHold = _ => throw new TransactionException(new TransactionError(ErrorCode.PlcReadFailed, "gone"));
        await using ProgramRunner runner = await ArmAsync(Interlocked());

        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        Assert.Empty(_executor.Calls);
        AssertAnswer(succeeded: false, ErrorCode.PlcReadFailed);
    }

    // Confirming a start on its own and clearing the last answer share one
    // timeout, the answer's: a PLC program is told how long to wait from the
    // timeouts it knows, and that is not one of them. Risk: an answer that
    // comes after the PLC gave up, taken for the next request's.
    [Fact]
    public async Task ConfirmingAndClearing_ShareOneTimeout()
    {
        await using ProgramRunner runner = await ArmAsync(Interlocked() with { Steps = [Standard().Steps![1] with { Execute = new ExecuteStepConfig("dbo.Echo", [], []) }] }, TimeSpan.FromMilliseconds(600));
        _plc.ReadHold = ct => Task.Delay(400, ct);
        _plc.WriteDelay = TimeSpan.FromMilliseconds(400);

        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        Assert.Empty(_executor.Calls);
        AssertAnswer(succeeded: false, ErrorCode.WriteTimeout);
    }

    private static ConditionConfig Open() =>
        new(Not: new ConditionConfig(Compare: new CompareConfig(new TagConfig(InterlockAddress, "Flag"), ComparisonOperator.Equal, "true")));

    private static TransactionConfig Interlocked() => Standard() with { Start = new ConditionConfig(All: [Standard().Start!, Open()]) };

    private async Task<ProgramRunner> ArmAsync(TransactionConfig config, TimeSpan? answerTimeout = null)
    {
        var runner = new ProgramRunner(Parse(config), _plc, new RunnerContext(_executor, _gate, NullStationObserver.Instance, _log), answerTimeout ?? Timeouts.Write);
        await runner.ArmAsync(Ct);
        return runner;
    }

    private void AssertAnswer(bool succeeded, ErrorCode code)
    {
        Assert.Equal(succeeded, _plc.LastWritten(DoneAddress));
        Assert.Equal(!succeeded, _plc.LastWritten(ErrorAddress));
        Assert.Equal((int)code, _plc.LastWritten(ErrorCodeAddress));
    }
}
