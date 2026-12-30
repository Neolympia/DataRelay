using System.Text.Json;
using DataRelay.Contracts;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Observability;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Runtime;
using Xunit;
using static DataRelay.Testing.TestProgram;

namespace DataRelay.Engine.Tests.Runtime;

// The runner of programs written as blocks, against an in-memory PLC and a
// fake database. The rules it must keep are those in ProgramRunner's header
// comment; the rest is what blocks add.
public sealed class ProgramRunnerTests : IDisposable
{
    // ProgramRunner's event id for superseding a run still in flight.
    private const int Superseding = 1103;

    // ProgramRunner's event id for a run that ended superseded.
    private const int RunSuperseded = 1104;

    private readonly FakePlcSession _plc = new();
    private readonly FakeProcedureExecutor _executor = new();
    private readonly SemaphoreSlim _gate = new(4);
    private readonly RecordingLogger _log = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _gate.Dispose();
        _executor.Started.Dispose();
    }

    // A run goes through its blocks top to bottom, feeding each the data the
    // earlier ones produced, then answers Done with no error and resets the
    // trigger. A different order, or no answer, leaves the PLC program
    // waiting or acting on data that is not there yet.
    [Fact]
    public async Task Start_RunsTheBlocksInOrder_AndAnswers()
    {
        _plc.Set(TriggerAddress, (short)0);
        _plc.Set(InputAddress, 42);
        _executor.Outputs = [7];
        await using ProgramRunner runner = await ArmAsync(Standard());

        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        Assert.Equal([42], Assert.Single(_executor.Calls));
        Assert.Equal(7, _plc.LastWritten(OutputAddress));
        AssertAnswer(succeeded: true, ErrorCode.None);
        Assert.Equal((short)0, _plc.LastWritten(TriggerAddress));
    }

    // The reset the answer writes is not taken as the trigger's value: a run
    // starts only from a passage from false to true the engine has seen. A
    // trigger raised again before it was seen low is still the request just
    // answered, so nothing runs and the PLC reaches its own timeout. Taking
    // the written value instead would start a run from a low nobody saw, and
    // a late notification of that low could start a second one. Tried with
    // the reset never notified and the trigger heard high again.
    [Fact]
    public async Task AResetNeverSeenLow_StartsNothingAgain()
    {
        _plc.Set(TriggerAddress, (short)0);
        _plc.Set(InputAddress, 42);
        await using ProgramRunner runner = await ArmAsync(Standard());

        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();
        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        Assert.Single(_executor.Calls);
    }

    // Arming asks the session for each start tag at the transaction's
    // overclock, and for the subscription when it has none; a value lost on
    // the way would leave an overclocked transaction at the server's
    // minimums, or load the PLC with reads nobody asked for. Tried with no
    // overclock and with 10 ms.
    [Theory]
    [InlineData(null)]
    [InlineData(10)]
    public async Task Arming_AsksForTheStartAtTheTransactionsOverclock(int? overclock)
    {
        await using ProgramRunner runner = await ArmAsync(Standard() with { Overclock = overclock });

        Assert.Equal(overclock, _plc.OverclockOf(TriggerAddress));
    }

    // A read block hands the session the same tag list object on every run,
    // so the session can prepare its request once and reuse it instead of
    // rebuilding it at each start.
    [Fact]
    public async Task EveryRun_ReadsABlockThroughTheSameList()
    {
        await using ProgramRunner runner = await ArmAsync(Standard());

        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();
        _plc.Raise(TriggerAddress, (short)0);
        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        Assert.Equal(2, _plc.ReadLists.Count);
        Assert.Same(_plc.ReadLists[0], _plc.ReadLists[1]);
    }

    // Every run first clears the answer the last one left - Done, the error
    // code, the message - so the PLC never reads an old result as the new
    // one.
    [Fact]
    public async Task Start_ClearsTheLastAnswerBeforeTheFirstBlock()
    {
        _plc.Set(DoneAddress, true);
        await using ProgramRunner runner = await ArmAsync(Standard());

        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        IReadOnlyList<PlcValueWrite> first = _plc.Writes[0];
        Assert.Equal(false, Assert.Single(first, write => write.Tag.Address == DoneAddress).Value);
        Assert.Equal(0, Assert.Single(first, write => write.Tag.Address == ErrorCodeAddress).Value);
        Assert.Equal(string.Empty, Assert.Single(first, write => write.Tag.Address == ErrorMessageAddress).Value);
    }

    // Arming reads the start condition's tags as a baseline: a condition
    // already true at that moment is not a start, since nobody asked for a
    // run then, and nothing runs or is written.
    [Fact]
    public async Task AConditionAlreadyTrue_WhenArmed_StartsNothing()
    {
        _plc.Set(TriggerAddress, (short)1);
        await using ProgramRunner runner = await ArmAsync(Standard());

        await runner.DrainAsync();

        Assert.Empty(_executor.Calls);
        Assert.Empty(_plc.Writes);
    }

    // When a procedure fails the run stops there: the PLC is answered with
    // Error, the failure's code and its formatted message, and the blocks
    // below, which write the results, never run. Writing results of a
    // procedure that failed would hand the PLC data nobody computed.
    [Fact]
    public async Task ProcedureFailure_AnswersWithItsCode_AndWritesNothingBelow()
    {
        _executor.Failure = new TransactionError(ErrorCode.ProcedureFailed, "Deadlock victim");
        _plc.Set(InputAddress, 1);
        await using ProgramRunner runner = await ArmAsync(Standard());

        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        AssertAnswer(succeeded: false, ErrorCode.ProcedureFailed);
        Assert.DoesNotContain(_plc.Writes, batch => batch.Any(write => write.Tag.Address == OutputAddress));
        Assert.StartsWith("E20001", (string)_plc.LastWritten(ErrorMessageAddress)!, StringComparison.Ordinal);
    }

    // What reached the database finishes; the older run then writes
    // nothing, and only the newer request is answered.
    [Fact]
    public async Task StartedAgain_WhileTheProcedureRuns_LetsItFinishButAnswersOnlyTheNewer()
    {
        _executor.Delay = TimeSpan.FromMilliseconds(300);
        _executor.Outputs = [9];
        _plc.Set(InputAddress, 1);
        await using ProgramRunner runner = await ArmAsync(Standard());

        _plc.Raise(TriggerAddress, (short)1);
        await _executor.Started.WaitAsync(Ct);
        _plc.Set(InputAddress, 2);
        _plc.Raise(TriggerAddress, (short)0);
        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        Assert.Equal([[1], [2]], _executor.Calls);
        Assert.Equal(0, _executor.Cancelled);
        Assert.Single(_plc.Writes, batch => batch.Any(write => write.Tag.Address == OutputAddress));
        Assert.Single(_plc.Writes, batch => batch.Any(write => write.Tag.Address == DoneAddress && write.Value is true));
        Assert.Single(_log.Events, id => id == Superseding);
    }

    // A completed run records each of its phases once, in order, under its
    // name and the number of tags it moved (clearing 4, reading 1, the
    // procedure 0, writing 1, answering 5), with the time it took, and then
    // the whole run with its outcome. A phase missing or counted twice would
    // send the speed work after the wrong cost.
    [Fact]
    public async Task ACompletedRun_RecordsEachPhaseOnce_AndTheWholeRun()
    {
        using var recorded = new RecordedMeasurements("Measured");
        _executor.Delay = TimeSpan.FromMilliseconds(50);
        _executor.Outputs = [7];
        _plc.Set(InputAddress, 42);
        await using ProgramRunner runner = await ArmAsync(Standard() with { Name = "Measured" });

        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        Assert.Equal(
            [("clear", 4), ("read", 1), ("execute", 0), ("write", 1), ("answer", 5)],
            recorded.Phases.Select(phase => ((string)phase["phase"]!, (int)phase["tags"]!)));
        Assert.True(recorded.Phases.Single(phase => Equals(phase["phase"], "execute")).Seconds >= 0.04);
        RecordedMeasurements.Measurement run = Assert.Single(recorded.Runs);
        Assert.Equal("succeeded", run["outcome"]);
        Assert.True(run.Seconds >= recorded.Phases.Sum(phase => phase.Seconds));
    }

    // A phase that fails is not recorded, nor are the blocks it skipped: its
    // time would be the failure's, not the PLC's or the database's. The run
    // is still recorded, as failed, once its answer is written.
    [Fact]
    public async Task AFailedProcedure_IsNotRecorded_AndTheRunIsRecordedAsFailed()
    {
        using var recorded = new RecordedMeasurements("MeasuredFailing");
        _executor.Failure = new TransactionError(ErrorCode.ProcedureFailed, "Deadlock victim");
        _plc.Set(InputAddress, 1);
        await using ProgramRunner runner = await ArmAsync(Standard() with { Name = "MeasuredFailing" });

        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        Assert.Equal(["clear", "read", "answer"], recorded.Phases.Select(phase => (string)phase["phase"]!));
        Assert.Equal("failed", Assert.Single(recorded.Runs)["outcome"]);
    }

    // A newer start supersedes the run in flight: if its procedure has not
    // begun yet, it never begins, so only the newest request reaches the
    // database.
    [Fact]
    public async Task StartedAgain_BeforeTheProcedureStarted_DropsTheOlderRun()
    {
        _plc.WriteDelay = TimeSpan.FromMilliseconds(200);
        _plc.Set(InputAddress, 1);
        await using ProgramRunner runner = await ArmAsync(Standard());

        _plc.Raise(TriggerAddress, (short)1);
        _plc.Raise(TriggerAddress, (short)0);
        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        Assert.Single(_executor.Calls);
    }

    // Stopping never cancels: the run in flight runs to the end, procedure
    // included, and answers the PLC before the runner lets go.
    [Fact]
    public async Task Stopping_WhileARunIsInFlight_LetsItFinishAndAnswer()
    {
        _executor.Delay = TimeSpan.FromMilliseconds(300);
        _executor.Outputs = [2];
        _plc.Set(InputAddress, 1);
        ProgramRunner runner = await ArmAsync(Standard());
        _plc.Raise(TriggerAddress, (short)1);
        await _executor.Started.WaitAsync(Ct);

        await runner.DisposeAsync();

        Assert.Equal(0, _executor.Cancelled);
        AssertAnswer(succeeded: true, ErrorCode.None);
    }

    // While a runner stops, waiting for its run in flight, a new start is
    // not served; it is left to the PLC's own timeout and retry, as across a
    // restart.
    [Fact]
    public async Task Stopping_AStartDuringTheWait_StartsNothingNew()
    {
        _executor.Delay = TimeSpan.FromMilliseconds(300);
        _plc.Set(InputAddress, 1);
        ProgramRunner runner = await ArmAsync(Standard());
        _plc.Raise(TriggerAddress, (short)1);
        await _executor.Started.WaitAsync(Ct);

        ValueTask stopping = runner.DisposeAsync();
        _plc.Raise(TriggerAddress, (short)0);
        _plc.Raise(TriggerAddress, (short)1);
        await stopping;

        Assert.Single(_executor.Calls);
        Assert.Equal(0, _executor.Cancelled);
    }

    // However stuck the database is, stopping ends: the block's timeout
    // closes the run with its error, which the PLC is still told.
    [Fact]
    public async Task Stopping_DatabaseNotAnswering_EndsAtTheBlocksTimeoutWithAnError()
    {
        _executor.Delay = TimeSpan.FromMinutes(5);
        _plc.Set(InputAddress, 1);
        TransactionConfig config = Standard();
        StepConfig execute = config.Steps![1];
        ProgramRunner runner = await ArmAsync(config with
        {
            Steps = [config.Steps[0], execute with { Execute = execute.Execute! with { TimeoutMs = 200 } }, config.Steps[2]]
        });
        _plc.Raise(TriggerAddress, (short)1);
        await _executor.Started.WaitAsync(Ct);

        await runner.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10), Ct);

        AssertAnswer(succeeded: false, ErrorCode.ExecuteTimeout);
    }

    // A burst of starts during one run leaves one run behind it, with the
    // last data, not one per start.
    [Fact]
    public async Task StartedAgainInABurst_RunsOnlyTheLast()
    {
        _executor.Delay = TimeSpan.FromMilliseconds(300);
        _plc.Set(InputAddress, 1);
        await using ProgramRunner runner = await ArmAsync(Standard());

        _plc.Raise(TriggerAddress, (short)1);
        await _executor.Started.WaitAsync(Ct);
        for (int value = 2; value <= 4; value++)
        {
            _plc.Set(InputAddress, value);
            _plc.Raise(TriggerAddress, (short)0);
            _plc.Raise(TriggerAddress, (short)1);
        }

        await runner.DrainAsync();

        Assert.Equal([[1], [4]], _executor.Calls);
    }

    // The next start after an answered run is a new request, not a
    // superseded one; saying otherwise every run sends whoever reads the log
    // after a PLC that double-fires.
    [Fact]
    public async Task NextStart_AfterTheRunAnswered_SupersedesNothing()
    {
        _plc.Set(InputAddress, 1);
        await using ProgramRunner runner = await ArmAsync(Standard());

        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();
        _plc.Raise(TriggerAddress, (short)0);
        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        Assert.Equal(2, _executor.Calls.Count);
        Assert.Equal(0, _executor.Cancelled);
        Assert.DoesNotContain(Superseding, _log.Events);
    }

    // However many transactions start together, no more procedures run at
    // once than the station allows, so a burst on the line cannot swamp the
    // database.
    [Fact]
    public async Task ExecuteGate_BoundsHowManyProceduresRunAtOnce()
    {
        using var gate = new SemaphoreSlim(1);
        _executor.Delay = TimeSpan.FromMilliseconds(100);
        _plc.Set(InputAddress, 1);
        string otherTrigger = Address("OtherTrigger");
        TransactionConfig other = Standard() with
        {
            Name = "Other",
            Start = new ConditionConfig(Compare: new CompareConfig(new TagConfig(otherTrigger, "Small"), ComparisonOperator.Equal, "1")),
            End = null
        };
        await using var first = new ProgramRunner(Parse(Standard()), _plc, new RunnerContext(_executor, gate, NullStationObserver.Instance, _log), Timeouts.Write);
        await using var second = new ProgramRunner(Parse(other), _plc, new RunnerContext(_executor, gate, NullStationObserver.Instance, _log), Timeouts.Write);
        await first.ArmAsync(Ct);
        await second.ArmAsync(Ct);

        _plc.Raise(TriggerAddress, (short)1);
        _plc.Raise(otherTrigger, (short)1);
        await Task.WhenAll(first.DrainAsync(), second.DrainAsync());

        Assert.Equal(2, _executor.Calls.Count);
        Assert.Equal(1, _executor.MaxConcurrent);
    }

    // A named read goes to a procedure as one JSON object; a JSON object
    // coming back is written to the tags by key.
    [Fact]
    public async Task Packets_TravelAsJson_BothWays()
    {
        TransactionConfig config = Standard() with
        {
            Steps =
            [
                Standard().Steps![0],
                new StepConfig(Execute: new ExecuteStepConfig(
                    "dbo.Packets",
                    [new ProcedureInputConfig("Dati", "text", FromPacket: "Ingressi")],
                    [new ProcedureOutputConfig("Esito", "text", ToPacket: "Esito")])),
                new StepConfig(Write: new WriteStepConfig(null, [new WriteTagConfig(OutputAddress, "Count", From: "Risultato")], FromPacket: "Esito"))
            ]
        };
        _plc.Set(InputAddress, 42);
        _executor.Outputs = ["""{"risultato": 43, "extra": "ignored"}"""];
        await using ProgramRunner runner = await ArmAsync(config);

        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        using JsonDocument sent = JsonDocument.Parse((string)Assert.Single(Assert.Single(_executor.Calls))!);
        Assert.Equal(42, sent.RootElement.GetProperty("In").GetInt32());
        Assert.Equal(43, _plc.LastWritten(OutputAddress));
        AssertAnswer(succeeded: true, ErrorCode.None);
    }

    // A packet that lacks a key a tag is to be written from is an error of
    // the run, answered to the PLC with its own code, not a silent skip,
    // and the tag is not written at all: a value invented for a missing key
    // would hand the PLC data nobody computed.
    [Fact]
    public async Task APacketBackWithoutAKeyATagNeeds_IsAnErrorOfTheRun()
    {
        TransactionConfig config = Standard() with
        {
            Steps =
            [
                new StepConfig(Execute: new ExecuteStepConfig("dbo.Packets", [], [new ProcedureOutputConfig("Esito", "text", ToPacket: "Esito")])),
                new StepConfig(Write: new WriteStepConfig(null, [new WriteTagConfig(OutputAddress, "Count", From: "Risultato")], FromPacket: "Esito"))
            ]
        };
        _executor.Outputs = ["""{"altro": 1}"""];
        await using ProgramRunner runner = await ArmAsync(config);

        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        AssertAnswer(succeeded: false, ErrorCode.PacketKeyMissing);
        Assert.DoesNotContain(_plc.Writes, batch => batch.Any(write => write.Tag.Address == OutputAddress));
    }

    // A value that cannot be represented in the tag it is written to stops
    // the run and is answered to the PLC as not convertible, instead of
    // being truncated or wrapped into a different number; the tag is not
    // written at all, so the PLC never holds a number nobody computed.
    [Fact]
    public async Task AValueThatDoesNotFitItsTag_StopsTheRun()
    {
        TransactionConfig config = Standard() with
        {
            Steps =
            [
                Standard().Steps![0],
                new StepConfig(Execute: new ExecuteStepConfig("dbo.Echo", [new ProcedureInputConfig("In", "whole", "In")], [new ProcedureOutputConfig("Out", "whole", "Out")])),
                new StepConfig(Write: new WriteStepConfig(null, [new WriteTagConfig(OutputAddress, "Small", From: "Out")]))
            ]
        };
        _plc.Set(InputAddress, 1);
        _executor.Outputs = [70000];
        await using ProgramRunner runner = await ArmAsync(config);

        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        AssertAnswer(succeeded: false, ErrorCode.ValueNotConvertible);
        Assert.DoesNotContain(_plc.Writes, batch => batch.Any(write => write.Tag.Address == OutputAddress));
    }

    // A datum's value the parameter does not hold, past a 16-bit number,
    // stops the run before the database is called and is answered to the
    // PLC as not convertible; a value that fits goes in. Risk: a call
    // failing inside the database's client.
    [Theory]
    [InlineData(70000, false)]
    [InlineData(-32767, true)]
    public async Task ADatumTheParameterDoesNotHold_StopsTheRunBeforeTheDatabase(int read, bool sent)
    {
        TransactionConfig config = Standard() with
        {
            Steps =
            [
                Standard().Steps![0],
                new StepConfig(Execute: new ExecuteStepConfig("dbo.Echo", [new ProcedureInputConfig("In", "small", "In")], []))
            ]
        };
        _plc.Set(InputAddress, read);
        await using ProgramRunner runner = await ArmAsync(config);

        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        AssertAnswer(succeeded: sent, sent ? ErrorCode.None : ErrorCode.ValueNotConvertible);
        Assert.Equal(sent ? 1 : 0, _executor.Calls.Count);
    }

    // A run's message names a procedure parameter as the station's database
    // provider writes it, whichever message it is: a value the parameter
    // does not take, a packet that comes back as no JSON object, an output
    // that does not fit its datum. Risk: the engine writing one database's
    // spelling for every provider, and a message naming a parameter its
    // procedure does not have.
    [Theory]
    [InlineData("input")]
    [InlineData("packet")]
    [InlineData("output")]
    public async Task ARunsMessage_NamesAParameterAsItsProviderWritesIt(string which)
    {
        StepConfig execute = which switch
        {
            "input" => new StepConfig(Execute: new ExecuteStepConfig("dbo.Echo", [new ProcedureInputConfig("In", "small", "In")], [])),
            "packet" => new StepConfig(Execute: new ExecuteStepConfig("dbo.Echo", [], [new ProcedureOutputConfig("In", "text", ToPacket: "Esito")])),
            _ => new StepConfig(Execute: new ExecuteStepConfig("dbo.Echo", [], [new ProcedureOutputConfig("In", "small", To: "Back")]))
        };
        TransactionConfig config = Standard() with { Steps = [Standard().Steps![0], execute], End = Answers(100) with { Reset = Standard().End!.Reset } };
        _plc.Set(InputAddress, 70000);
        _executor.Outputs = [which == "packet" ? "[]" : (object)70000];
        await using ProgramRunner runner = await ArmAsync(config);

        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        Assert.Equal(false, _plc.LastWritten(DoneAddress));
        Assert.Contains("#In", (string)_plc.LastWritten(ErrorMessageAddress)!, StringComparison.Ordinal);
        Assert.DoesNotContain("@In", (string)_plc.LastWritten(ErrorMessageAddress)!, StringComparison.Ordinal);
    }

    // A packet longer than a sized text parameter stops the run before the
    // database is called, answered as not convertible. Risk: SqlClient
    // cutting the JSON short in silence, and the procedure reading half an
    // object.
    [Fact]
    public async Task APacketTheParameterDoesNotHold_StopsTheRunBeforeTheDatabase()
    {
        TransactionConfig config = Standard() with
        {
            Steps =
            [
                Standard().Steps![0],
                new StepConfig(Execute: new ExecuteStepConfig("dbo.Echo", [new ProcedureInputConfig("Dati", "text(5)", FromPacket: "Ingressi")], []))
            ]
        };
        _plc.Set(InputAddress, 42);
        await using ProgramRunner runner = await ArmAsync(config);

        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        AssertAnswer(succeeded: false, ErrorCode.ValueNotConvertible);
        Assert.Empty(_executor.Calls);
    }

    // The second procedure takes what the first returned.
    [Fact]
    public async Task TwoProcedures_RunInOrder_TheSecondUsingTheFirstsOutput()
    {
        TransactionConfig config = Standard() with
        {
            Steps =
            [
                Standard().Steps![0],
                new StepConfig(Execute: new ExecuteStepConfig("dbo.First", [new ProcedureInputConfig("In", "whole", "In")], [new ProcedureOutputConfig("Mid", "whole", "Mid")])),
                new StepConfig(Execute: new ExecuteStepConfig("dbo.Second", [new ProcedureInputConfig("Mid", "whole", "Mid")], [new ProcedureOutputConfig("Out", "whole", "Out")])),
                Standard().Steps![2]
            ]
        };
        _plc.Set(InputAddress, 5);
        _executor.OutputsOf["dbo.First"] = [50L];
        _executor.OutputsOf["dbo.Second"] = [500];
        await using ProgramRunner runner = await ArmAsync(config);

        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        Assert.Equal(["dbo.First", "dbo.Second"], _executor.Procedures);
        Assert.Equal(50L, _executor.Calls[1][0]);
        Assert.Equal(500, _plc.LastWritten(OutputAddress));
    }

    // A variable lasts one run: what one run set, the next never sees.
    [Fact]
    public async Task Variables_StartFromTheirInitialValueEveryRun()
    {
        TransactionConfig config = Standard() with
        {
            Variables = [new VariableConfig("Tentativi", "Count", Initial: "3")],
            Steps =
            [
                new StepConfig(Execute: new ExecuteStepConfig("dbo.Echo", [new ProcedureInputConfig("In", "whole", "Tentativi")], [])),
                new StepConfig(Set: new SetStepConfig("Tentativi", Value: "9"))
            ]
        };
        await using ProgramRunner runner = await ArmAsync(config);

        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();
        _plc.Raise(TriggerAddress, (short)0);
        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        Assert.Equal([[3], [3]], _executor.Calls);
    }

    // Every output the signature names has to come back; with fewer, the
    // blocks below would work from a value nobody gave, so the run stops
    // and answers ProcedureFailed.
    [Fact]
    public async Task AProcedureReturningFewerValuesThanItsSignature_StopsTheRun()
    {
        _executor.Outputs = [];
        _plc.Set(InputAddress, 1);
        await using ProgramRunner runner = await ArmAsync(Standard());

        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        AssertAnswer(succeeded: false, ErrorCode.ProcedureFailed);
    }

    // A transaction with no end section writes only what its blocks write: no
    // clearing of an answer, no Done or Error, no reset. The engine adds no
    // handshake the program did not ask for.
    [Fact]
    public async Task WithoutAnEnd_NothingIsWrittenBeyondTheBlocks()
    {
        _plc.Set(InputAddress, 1);
        _executor.Outputs = [2];
        await using ProgramRunner runner = await ArmAsync(Standard() with { End = null });

        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        IReadOnlyList<PlcValueWrite> only = Assert.Single(_plc.Writes);
        Assert.Equal(OutputAddress, Assert.Single(only).Tag.Address);
    }

    // A notification the session could not turn into the tag's type, a date
    // of month 13 on a real PLC, is still a run once armed: the PLC is
    // answered with Error and the session's code, and nothing reaches the
    // database. The value is then unknown, so the next good one is a change
    // and starts an ordinary run. Without this, a PLC writing a broken date
    // would get no answer and the operator nothing but a log line.
    [Fact]
    public async Task AnUnreadableValue_OnceArmed_AnswersWithItsCode_AndTheNextGoodOneStarts()
    {
        var unreadable = new TransactionError(ErrorCode.ValueNotConvertible, "month 13");
        _plc.Set(StampAddress, new DateTime(2026, 10, 31));
        _plc.Set(InputAddress, 1);
        await using ProgramRunner runner = await ArmAsync(StartedByAChangeOfStamp());

        _plc.RaiseUnreadable(StampAddress, unreadable);
        await runner.DrainAsync();

        AssertAnswer(succeeded: false, ErrorCode.ValueNotConvertible);
        Assert.Empty(_executor.Calls);

        _plc.Raise(StampAddress, new DateTime(2026, 10, 31));
        await runner.DrainAsync();

        AssertAnswer(succeeded: true, ErrorCode.None);
        Assert.Single(_executor.Calls);
    }

    // An unreadable value as the first one a subscription delivers is only a
    // missing baseline, as any first value is never a start: nothing runs or
    // is written. The next good value is a change from the unknown and
    // starts a run. Starting on the first value would answer a request
    // nobody made at the moment the station came up.
    [Fact]
    public async Task AnUnreadableValue_WhenArmed_StartsNothing_ButTheNextGoodOneStarts()
    {
        _plc.SetUnreadable(StampAddress, new TransactionError(ErrorCode.ValueNotConvertible, "month 13"));
        _plc.Set(InputAddress, 1);
        await using ProgramRunner runner = await ArmAsync(StartedByAChangeOfStamp());

        await runner.DrainAsync();

        Assert.Empty(_executor.Calls);
        Assert.Empty(_plc.Writes);

        _plc.Raise(StampAddress, new DateTime(2026, 10, 31));
        await runner.DrainAsync();

        AssertAnswer(succeeded: true, ErrorCode.None);
    }

    // A session given up starts nothing more, though the PLC still speaks on it
    // until the station has closed it. Tried by raising the trigger after the
    // session was lost. Risk: a PLC whose trust was just taken away starting
    // procedures with its data for as long as it keeps the station from
    // finishing what it was doing.
    [Fact]
    public async Task AStartFromASessionGivenUp_StartsNothing()
    {
        _plc.Set(InputAddress, 1);
        await using ProgramRunner runner = await ArmAsync(Standard());

        _plc.DropConnection("The PLC's certificate is no longer trusted.");
        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        Assert.Empty(_executor.Calls);
        Assert.Empty(_plc.Writes);
    }

    // An unreadable value is a run even inside a condition that would not
    // start on it, a change of the stamp while the trigger is 0: whether
    // the condition holds cannot be known, and the PLC learns it through the
    // answer rather than through silence.
    [Fact]
    public async Task AnUnreadableValue_InAConditionThatWouldNotStart_StillAnswers()
    {
        _plc.Set(StampAddress, new DateTime(2026, 10, 31));
        _plc.Set(TriggerAddress, (short)0);
        await using ProgramRunner runner = await ArmAsync(Standard() with
        {
            Start = new ConditionConfig(All:
            [
                StartedByAChangeOfStamp().Start!,
                new ConditionConfig(Compare: new CompareConfig(new TagConfig(TriggerAddress, "Small"), ComparisonOperator.Equal, "1"))
            ])
        });

        _plc.RaiseUnreadable(StampAddress, new TransactionError(ErrorCode.ValueNotConvertible, "month 13"));
        await runner.DrainAsync();

        AssertAnswer(succeeded: false, ErrorCode.ValueNotConvertible);
        Assert.Empty(_executor.Calls);
    }

    // A run that a newer start superseded begins no block after the
    // procedure it was in: the procedure that reached the database finishes,
    // and nothing below it runs, not even a read, whose result no run would
    // use. Tried with a read after the procedure: the older run makes its
    // first read, the newer makes both. Risk: a superseded run going on
    // through the PLC reads after its turn, loading the PLC and the session
    // with work for a request already replaced.
    [Fact]
    public async Task ASupersededRun_BeginsNoBlockAfterItsProcedure()
    {
        _executor.Delay = TimeSpan.FromMilliseconds(300);
        _plc.Set(InputAddress, 1);
        TransactionConfig config = Standard();
        StepConfig late = new(Read: new ReadStepConfig(null, [new ReadTagConfig("Late", Address("Late"), "Count")]));
        await using ProgramRunner runner = await ArmAsync(config with { Steps = [config.Steps![0], config.Steps[1], late, config.Steps[2]] });

        _plc.Raise(TriggerAddress, (short)1);
        await _executor.Started.WaitAsync(Ct);
        _plc.Raise(TriggerAddress, (short)0);
        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        Assert.Equal(3, _plc.ReadLists.Count);
    }

    // A start that supersedes a run cancels it outside the runner's lock:
    // what the cancellation runs, the superseded run's own continuations
    // included, may need the lock in turn. Tried with a read held until it is
    // cancelled, whose cancellation asks the runner, from another thread, for
    // its run in flight. Risk: every value of the transaction waiting on
    // whatever a cancellation runs, and a deadlock once that waits on the
    // runner.
    [Fact]
    public async Task ASupersedingStart_CancelsTheRunOutsideTheRunnersLock()
    {
        ProgramRunner? runner = null;
        bool? reached = null;
        _plc.Set(InputAddress, 1);
        _plc.ReadHold = ct =>
        {
            ct.Register(() => reached = Task.Run(() => { _ = runner!.DrainAsync(); }).Wait(TimeSpan.FromSeconds(2)));
            return Task.Delay(Timeout.Infinite, ct);
        };
        runner = await ArmAsync(Standard());

        _plc.Raise(TriggerAddress, (short)1);
        await Eventually.TrueAsync(() => _plc.ReadLists.Count == 1);
        _plc.ReadHold = null;
        _plc.Raise(TriggerAddress, (short)0);
        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();
        await runner.DisposeAsync();

        Assert.True(reached);
    }

    // The newer run begins only once the older one is over: two runs of
    // one transaction never overlap, so a procedure is never called while the
    // call of the superseded run is still running, and the superseded one
    // says so once, in the log. Risk: two procedures of one transaction at
    // the database together, taking each other's locks, and a supersession
    // nobody could read of afterwards.
    [Fact]
    public async Task ANewerRun_WaitsForTheOlderOne_AndTheSupersessionIsLoggedOnce()
    {
        _executor.Delay = TimeSpan.FromMilliseconds(300);
        _plc.Set(InputAddress, 1);
        await using ProgramRunner runner = await ArmAsync(Standard());

        _plc.Raise(TriggerAddress, (short)1);
        await _executor.Started.WaitAsync(Ct);
        _plc.Raise(TriggerAddress, (short)0);
        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        Assert.Equal(2, _executor.Calls.Count);
        Assert.Equal(1, _executor.MaxConcurrent);
        Assert.Single(_log.Events, id => id == RunSuperseded);
    }

    // A start that comes while the runner is stopping begins nothing, not
    // even later: the run it would have made is not made once the run in
    // flight is over. Waited for here until the runner reports its last
    // run done. Risk: a run begun by the PLC during the stop, running
    // against a station already being replaced.
    [Fact]
    public async Task Stopping_AStartDuringTheWait_NeverBeginsARunAfterwards()
    {
        _executor.Delay = TimeSpan.FromMilliseconds(300);
        _plc.Set(InputAddress, 1);
        ProgramRunner runner = await ArmAsync(Standard());
        _plc.Raise(TriggerAddress, (short)1);
        await _executor.Started.WaitAsync(Ct);

        ValueTask stopping = runner.DisposeAsync();
        _plc.Raise(TriggerAddress, (short)0);
        _plc.Raise(TriggerAddress, (short)1);
        await stopping;
        await runner.DrainAsync();

        Assert.Single(_executor.Calls);
    }

    // A set block gives its variable its value for the blocks below, whose
    // writes carry it to the PLC: a variable starts false and the set makes
    // it true. Risk: a block that is read, validated and then skipped when it
    // runs, so that the PLC is told what the variable started as.
    [Fact]
    public async Task ASetBlock_GivesTheVariableItsValue_ForTheBlocksBelow()
    {
        TransactionConfig config = Standard();
        await using ProgramRunner runner = await ArmAsync(config with
        {
            Variables = [new VariableConfig("Esito", "Flag")],
            Steps =
            [
                new StepConfig(Set: new SetStepConfig("Esito", Value: "true")),
                new StepConfig(Write: new WriteStepConfig(null, [new WriteTagConfig(Address("Esito"), "Flag", From: "Esito")]))
            ]
        });

        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        Assert.Equal(true, _plc.LastWritten(Address("Esito")));
    }

    // When even the answer cannot be written, the runner says so through its
    // Faulted event, with the code of a handshake that failed and the reason
    // the write gave, and the run ends without an exception: the station
    // reconnects, the PLC is not left to a runner that went down silently.
    // Tried with every write to the PLC refused. Risk: a PLC left without
    // an answer, and a station that does not know it.
    [Fact]
    public async Task AnAnswerThatCannotBeWritten_IsReportedAsAFault()
    {
        List<TransactionError> faults = [];
        _plc.Set(InputAddress, 1);
        _plc.WriteFailure = new TransactionError(ErrorCode.WriteTimeout, "The PLC is down.");
        await using ProgramRunner runner = await ArmAsync(Standard());
        runner.Faulted += (_, fault) => faults.Add(fault);

        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        TransactionError reported = Assert.Single(faults);
        Assert.Equal((ErrorCode.HandshakeWriteFailed, "The PLC is down."), (reported.Code, reported.Detail));
    }

    // A failed run tells the station's observer the whole reason, whether the
    // PLC's tag holds only its start or the transaction has no tag for it.
    // Tried with a detail longer than the tag, then without the tag, then
    // without an end. Risk: a station shown as failed with nothing, or half a
    // sentence, to say why, and the rest only in the log.
    [Theory]
    [InlineData("tag")]
    [InlineData("noTag")]
    [InlineData("noEnd")]
    public async Task AFailedRun_TellsTheObserverTheWholeReason_WhateverThePlcIsGiven(string answer)
    {
        var observer = new RecordingObserver();
        string detail = new('x', 200);
        _executor.Failure = new TransactionError(ErrorCode.ProcedureFailed, detail);
        _plc.Set(InputAddress, 1);
        TransactionConfig config = Standard();
        EndConfig? end = answer switch
        {
            "tag" => config.End,
            "noTag" => config.End! with { ErrorMessage = null },
            _ => null
        };
        await using ProgramRunner runner = await ArmAsync(config with { End = end }, observer);

        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        Assert.Equal(["started", $"failed: E20001 The stored procedure reported an error. {detail}"], observer.Reports);
        if (answer == "tag")
        {
            Assert.EndsWith("...", (string)_plc.LastWritten(ErrorMessageAddress)!, StringComparison.Ordinal);
        }
    }

    // A run that ended tells the station's observer how: a failed one as
    // failed, one superseded by a newer start as
    // superseded, never as a success or a failure, and the newer one as it
    // ended. Tried with a failing procedure, then with a run started again
    // while its procedure runs. Risk: a superseded run counted as a success
    // or as a failure.
    [Fact]
    public async Task ARunsEnd_ReachesTheObserverAsItEnded()
    {
        var observer = new RecordingObserver();
        _executor.Failure = new TransactionError(ErrorCode.ProcedureFailed, "Deadlock victim");
        _executor.Delay = TimeSpan.FromMilliseconds(300);
        _plc.Set(InputAddress, 1);
        await using ProgramRunner runner = await ArmAsync(Standard(), observer);

        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();
        _executor.Failure = null;
        _plc.Raise(TriggerAddress, (short)0);
        _plc.Raise(TriggerAddress, (short)1);
        await _executor.Started.WaitAsync(Ct);
        await _executor.Started.WaitAsync(Ct);
        _plc.Raise(TriggerAddress, (short)0);
        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        Assert.Equal(["started", "failed: E20001 The stored procedure reported an error. Deadlock victim", "started", "superseded", "started", "succeeded"], observer.Reports);
    }

    // Whatever the database's client throws that nobody foresaw, a
    // cancellation of its own included, the run is answered to the PLC as an
    // unexpected failure. Risk: a run ending in an exception, the PLC left
    // without an answer and the station not told.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnUnforeseenFailure_IsAnsweredAsUnexpected(bool cancellation)
    {
        _executor.Crash = cancellation ? new OperationCanceledException("The client gave up.") : new InvalidOperationException("The client fell over.");
        _plc.Set(InputAddress, 1);
        await using ProgramRunner runner = await ArmAsync(Standard());

        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        AssertAnswer(succeeded: false, ErrorCode.UnexpectedFailure);
    }

    // A start tag holding what its type does not admit starts no run when it
    // is the first value heard, which only leaves no baseline, and starts one
    // answered as not convertible when it comes later. Risk: a PLC asking
    // for runs that never come with nobody told why, or a run started by the
    // value found when arming.
    [Fact]
    public async Task AStartValueItsTypeDoesNotAdmit_IsAnsweredOnlyOnceArmed()
    {
        string word = Address("Word");
        _plc.Set(word, "go\u4E00");
        _plc.Set(InputAddress, 1);
        await using ProgramRunner runner = await ArmAsync(Standard() with
        {
            Start = new ConditionConfig(Compare: new CompareConfig(new TagConfig(word, "Note", 10), ComparisonOperator.Equal, "go"))
        });
        await runner.DrainAsync();
        Assert.Empty(_plc.Writes);

        _plc.Raise(word, "go\u4E01");
        await runner.DrainAsync();

        AssertAnswer(succeeded: false, ErrorCode.ValueNotConvertible);
        Assert.Empty(_executor.Calls);
    }

    // An answer whose write the session cancels of its own accord, the run
    // not being superseded, is a fault like any other failed answer, with
    // the reason the session gave. Risk: the exception escaping the run, the
    // PLC without an answer and the station not told.
    [Fact]
    public async Task AnAnswerTheSessionCancels_IsReportedAsAFault()
    {
        List<TransactionError> faults = [];
        _plc.Set(InputAddress, 1);
        _plc.WriteCrash = new OperationCanceledException("The session gave up.");
        await using ProgramRunner runner = await ArmAsync(Standard());
        runner.Faulted += (_, fault) => faults.Add(fault);

        _plc.Raise(TriggerAddress, (short)1);
        await runner.DrainAsync();

        TransactionError reported = Assert.Single(faults);
        Assert.Equal((ErrorCode.HandshakeWriteFailed, "The session gave up."), (reported.Code, reported.Detail));
    }

    private static readonly string StampAddress = Address("Stamp");

    private static TransactionConfig StartedByAChangeOfStamp() => Standard() with
    {
        Start = new ConditionConfig(Event: new EventConfig(new TagConfig(StampAddress, "Stamp"), EventKind.Changed))
    };

    private async Task<ProgramRunner> ArmAsync(TransactionConfig config, IStationObserver? observer = null)
    {
        var runner = new ProgramRunner(Parse(config), _plc, new RunnerContext(_executor, _gate, observer ?? NullStationObserver.Instance, _log), Timeouts.Write);
        await runner.ArmAsync(Ct);
        return runner;
    }

    private void AssertAnswer(bool succeeded, ErrorCode code)
    {
        Assert.Equal(succeeded, _plc.LastWritten(DoneAddress));
        Assert.Equal(!succeeded, _plc.LastWritten(ErrorAddress));
        Assert.Equal((int)code, _plc.LastWritten(ErrorCodeAddress));
    }

    // What the runner reports of its runs, in order.
    private sealed class RecordingObserver : IStationObserver
    {
        private readonly List<string> _reports = [];

        public IReadOnlyList<string> Reports
        {
            get
            {
                lock (_reports)
                {
                    return [.. _reports];
                }
            }
        }

        public void Connecting()
        {
        }

        public void Connected()
        {
        }

        public void Disconnected(string? reason)
        {
        }

        public void CredentialUnusable(string reason)
        {
        }

        public void Warned(PlcWarning warning)
        {
        }

        public void Revised(Station station, IReadOnlyCollection<string> restarted)
        {
        }

        public void RunStarted(string transaction) => Add("started");

        public void RunSucceeded(string transaction, TimeSpan duration) => Add("succeeded");

        public void RunFailed(string transaction, TimeSpan duration, string message) => Add($"failed: {message}");

        public void RunSuperseded(string transaction) => Add("superseded");

        private void Add(string report)
        {
            lock (_reports)
            {
                _reports.Add(report);
            }
        }
    }
}
