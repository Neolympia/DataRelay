using DataRelay.Contracts;
using DataRelay.Engine.Programs;
using DataRelay.Engine.Programs.Reading;
using DataRelay.Engine.Validation;
using Xunit;

namespace DataRelay.Engine.Tests.Programs.Reading;

// Each test starts from the program drawn in docs/block-transactions.md and
// written in full in docs/pieces/siemens.md, known good, and breaks exactly
// one thing, so a failure points at the rule that stopped working rather than
// at the fixture.
public sealed class ProgramParserTests
{
    private static readonly PhaseTimeouts Defaults = new(TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(500));

    // A program that follows every rule is read whole: the start condition,
    // the blocks in file order with their kinds, the variables, each timeout
    // (its own or the station default) and the end block, with no warnings.
    // Anything dropped or reordered would make the engine run something other
    // than what the file says.
    [Fact]
    public void ValidProgram_ArrivesTypedAndInOrder()
    {
        ProgramParseResult result = Parse(Valid());

        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        TransactionProgram program = result.Program;
        Compare trigger = Assert.IsType<Compare>(Assert.IsType<AllOf>(program.Start).Parts[0]);
        Assert.Equal((short)1, trigger.Value);
        Assert.Equal(
            [typeof(ReadStep), typeof(ExecuteStep), typeof(SetStep), typeof(ExecuteStep), typeof(WriteStep)],
            program.Steps.Select(step => step.GetType()));

        ExecuteStep check = Assert.IsType<ExecuteStep>(program.Steps[1]);
        Assert.Equal(new Constant(2L), check.Inputs[1].Source);
        Assert.Equal(TimeSpan.FromSeconds(8), check.Timeout);
        Assert.Equal(Defaults.Read, program.Steps[0].Timeout);
        Assert.Equal(false, Assert.Single(program.Variables).Initial);
        Assert.True(program.End!.Answers);
        Assert.Equal((short)0, Assert.Single(program.End.Resets).Value);
        Assert.Empty(result.Warnings);
    }

    // A record compares lists by reference, yet two programs read from the
    // same file must be equal: otherwise every reload would look like a
    // change and restart a transaction that nobody touched.
    [Fact]
    public void SameFileParsedTwice_GivesEqualPrograms()
    {
        Assert.Equal(Parse(Valid()).Program, Parse(Valid()).Program);
        Assert.NotEqual(Parse(Valid()).Program, Parse(WithStep(1, Execute(timeoutMs: 9000))).Program);
    }

    // Blocks run top to bottom, so a datum can only be used below the block
    // that gives it a value; used above, it would be read before it exists,
    // and the file is refused.
    [Fact]
    public void Datum_UsedAboveTheBlockThatGivesItAValue_IsRejected()
    {
        TransactionConfig config = Valid() with { Steps = [Valid().Steps![1], Valid().Steps![0], .. Valid().Steps!.Skip(2)] };

        AssertRejected(config, "$.Steps[0].Execute.Inputs[0].From");
    }

    // A name receives a value once, because the blocks below could not tell
    // which of two values they get; a declared variable is the exception,
    // since it exists to be filled by several blocks. A repeat would silently
    // let one value win.
    [Fact]
    public void Datum_GivenAValueTwice_IsRejected_UnlessItIsAVariable()
    {
        StepConfig again = new(Read: new ReadStepConfig(null, [new ReadTagConfig("OrderId", Node("Again"), "Count")]));
        TransactionConfig twice = Valid() with { Steps = [.. Valid().Steps!.Take(1), again, .. Valid().Steps!.Skip(1)] };
        StepConfig fillsVariable = new(Read: new ReadStepConfig(null, [new ReadTagConfig("Esito", Node("Esito"), "Flag")]));
        TransactionConfig variable = Valid() with { Steps = [fillsVariable, .. Valid().Steps!] };

        AssertRejected(twice, "$.Steps[1].Read.Tags[0].As");
        Assert.True(Parse(variable).Succeeded);
    }

    // A datum can only go into a parameter of a kind it fits; text into an
    // int parameter is refused when the file is read, not as a SQL error on
    // the line.
    [Fact]
    public void Datum_OfAKindTheParameterCannotTake_IsRejected()
    {
        StepConfig text = new(Read: new ReadStepConfig(null, [new ReadTagConfig("Testo", Node("Testo"), "Note", 20)]));
        TransactionConfig config = Valid() with { Steps = [text, .. Valid().Steps!.Take(1), Execute(from: "Testo"), .. Valid().Steps!.Skip(2)] };

        AssertRejected(config, "$.Steps[2].Execute.Inputs[0].From");
    }

    // A tag goes into a parameter only of a time that means the same: a date
    // or a moment into a moment, a time of day into a time of day, a
    // duration into a whole number; never a moment into a time of day, a
    // duration into a time of day, nor anything into a moment with an
    // offset. Risk: a value the database refuses only when a run reaches it,
    // or an offset nobody chose.
    [Theory]
    [InlineData("Day", "moment", true)]
    [InlineData("Clock", "time", true)]
    [InlineData("Span", "whole", true)]
    [InlineData("Stamp", "time", false)]
    [InlineData("Day", "time", false)]
    [InlineData("Span", "time", false)]
    [InlineData("Stamp", "offset", false)]
    public void ATag_GoesIntoAParameterOfTheSameTimeOnly(string tagType, string parameterType, bool accepted)
    {
        StepConfig read = new(Read: new ReadStepConfig(null, [new ReadTagConfig("Tempo", Node("Tempo"), tagType)]));
        TransactionConfig config = Valid() with { Steps = [read, .. Valid().Steps!.Take(1), Execute(from: "Tempo", inputType: parameterType), .. Valid().Steps!.Skip(2)] };

        ProgramParseResult result = Parse(config);

        Assert.Equal(accepted, result.Succeeded);
        Assert.Equal(!accepted, result.Errors.Any(error => error.Path == "$.Steps[2].Execute.Inputs[0].From"));
    }

    // A moment with an offset from UTC goes from one procedure to another,
    // which no PLC type stands between. Risk: a procedure's datetimeoffset
    // that could reach no other procedure either.
    [Fact]
    public void AMomentWithAnOffset_GoesFromOneProcedureToAnother()
    {
        StepConfig stamped = new(Execute: new ExecuteStepConfig("dbo.Timbra", [], [new ProcedureOutputConfig("At", "offset", "At")], 8000));
        StepConfig kept = new(Execute: new ExecuteStepConfig("dbo.Registra", [new ProcedureInputConfig("At", "offset", "At")], [], 8000));
        TransactionConfig config = Valid() with { Steps = [.. Valid().Steps!.Take(2), stamped, kept, .. Valid().Steps!.Skip(2)] };

        Assert.True(Parse(config).Succeeded, string.Join("; ", Parse(config).Errors));
    }

    // Kinds, not exact types: a whole number fits a real parameter.
    [Fact]
    public void WholeNumber_IntoARealParameter_IsAccepted()
    {
        TransactionConfig config = WithStep(1, Execute(inputType: "real"));

        Assert.True(Parse(config).Succeeded, string.Join("; ", Parse(config).Errors));
    }

    // Every procedure input takes its value from exactly one source; given
    // both a datum and a fixed value, or neither, the parameter's value would
    // be ambiguous or undefined.
    [Theory]
    [InlineData("OrderId", "2")]
    [InlineData(null, null)]
    public void Input_WithBothOrNeitherSource_IsRejected(string? from, string? value)
    {
        StepConfig execute = new(Execute: new ExecuteStepConfig("dbo.Controlla", [new ProcedureInputConfig("OrderId", "whole", from, value)], []));

        AssertRejected(WithStep(1, execute), "$.Steps[1].Execute.Inputs[0]");
    }

    // A fixed value must be a valid literal of its parameter's type, checked
    // when the file is read; a typo such as text for an int would otherwise
    // surface only as a database error in the plant.
    [Fact]
    public void FixedValue_NotOfTheParametersKind_IsRejected()
    {
        StepConfig execute = new(Execute: new ExecuteStepConfig("dbo.Controlla", [new ProcedureInputConfig("OrderId", "whole", Value: "due")], []));

        AssertRejected(WithStep(1, execute), "$.Steps[1].Execute.Inputs[0].Value");
    }

    // An output may fill a variable only if the variable can hold its kind,
    // so a value never changes meaning silently between the procedure and the
    // PLC.
    [Fact]
    public void Output_IntoAVariableThatCannotHoldIt_IsRejected()
    {
        StepConfig execute = new(Execute: new ExecuteStepConfig(
            "dbo.Controlla",
            [new ProcedureInputConfig("OrderId", "whole", "OrderId")],
            [new ProcedureOutputConfig("Allowed", "text(10)", "Esito")]));

        AssertRejected(WithStep(1, execute), "$.Steps[1].Execute.Outputs[0].To");
    }

    // A datum whose type has values the parameter does not hold, a 32-bit
    // number into a 16-bit one, is a warning on its From: the program stands
    // and a run stops on a value that does not fit. One whose every value
    // fits warns of nothing. Risk: the integrator learning of a narrow
    // parameter only when a run fails on the line.
    [Theory]
    [InlineData("small", true)]
    [InlineData("whole", false)]
    public void ADatumThatMayNotFitItsParameter_IsAWarning(string parameterType, bool warned)
    {
        StepConfig execute = new(Execute: new ExecuteStepConfig("dbo.Controlla", [new ProcedureInputConfig("OrderId", parameterType, "OrderId")], []));

        ProgramParseResult result = Parse(WithStep(3, execute));

        Assert.True(result.Succeeded);
        Assert.Equal(warned, result.Warnings.Any(warning =>
            warning.Code == ProgramCodes.ExecuteInputMayNotFit && warning.Path == "$.Steps[3].Execute.Inputs[0].From"));
    }

    // A packet has no limit, so it may outgrow a sized text and is a warning
    // there, and none into a text without a size. Risk: a run stopping on a
    // packet one character too long with nothing said when it was written.
    [Theory]
    [InlineData("text(8)", true)]
    [InlineData("text", false)]
    public void APacketIntoASizedText_IsAWarning(string parameterType, bool warned)
    {
        StepConfig execute = new(Execute: new ExecuteStepConfig("dbo.Registra", [new ProcedureInputConfig("Dati", parameterType, FromPacket: "Dati pezzo")], []));

        ProgramParseResult result = Parse(WithStep(3, execute));

        Assert.True(result.Succeeded);
        Assert.Equal(warned, result.Warnings.Any(warning => warning.Code == ProgramCodes.ExecutePacketMayOutgrow));
    }

    // An output that nothing takes is flagged but does not stop the program:
    // it cannot harm a run, so it is a warning and the program still
    // stands.
    [Fact]
    public void Output_TakenByNothing_IsAWarningNotAnError()
    {
        StepConfig execute = new(Execute: new ExecuteStepConfig(
            "dbo.Controlla",
            [new ProcedureInputConfig("OrderId", "whole", "OrderId")],
            [new ProcedureOutputConfig("Allowed", "flag"), new ProcedureOutputConfig("Allowed2", "flag", "Allowed")]));

        ProgramParseResult result = Parse(WithStep(1, execute));

        Assert.True(result.Succeeded);
        Assert.Contains(result.Warnings, warning => warning.Path == "$.Steps[1].Execute.Outputs[0].To");
    }

    // A datum that is read and never used is flagged with a warning, not an
    // error: it costs a read on every run and usually marks a forgotten
    // block, but it does not make the program wrong.
    [Fact]
    public void Datum_ReadAndNeverUsed_IsAWarning()
    {
        StepConfig extra = new(Read: new ReadStepConfig(null, [new ReadTagConfig("Inutile", Node("Inutile"), "Small")]));

        ProgramParseResult result = Parse(Valid() with { Steps = [extra, .. Valid().Steps!] });

        Assert.True(result.Succeeded);
        Assert.Contains(result.Warnings, warning => warning.Message.Contains("'Inutile'", StringComparison.Ordinal));
    }

    // A parameter name appears once in a procedure call across inputs and
    // outputs, however it is written (with or without the mark the
    // database's spelling puts before it, in any case); a repeat would make
    // the call ambiguous.
    [Fact]
    public void Parameters_RepeatedAcrossInputsAndOutputs_AreRejected()
    {
        StepConfig execute = new(Execute: new ExecuteStepConfig(
            "dbo.Controlla",
            [new ProcedureInputConfig("#OrderId", "whole", "OrderId")],
            [new ProcedureOutputConfig("orderid", "whole", "Nuovo")]));

        AssertRejected(WithStep(1, execute), "$.Steps[1].Execute");
    }

    // A set block can only assign to a declared variable; a mistyped name
    // would otherwise set a value nothing reads and leave the intended
    // variable unchanged.
    [Fact]
    public void Set_OfSomethingThatIsNotADeclaredVariable_IsRejected()
    {
        StepConfig set = new(Set: new SetStepConfig("Allowed", Value: "true"));

        AssertRejected(WithStep(2, set), "$.Steps[2].Set.Variable");
    }

    // A block is exactly one of read, execute, set or write; two at once
    // would leave the order of their effects undefined.
    [Fact]
    public void Block_WithTwoKindsAtOnce_IsRejected()
    {
        StepConfig both = new(Set: new SetStepConfig("Esito", Value: "true"), Write: new WriteStepConfig(null, []));

        AssertRejected(WithStep(2, both), "$.Steps[2]");
    }

    // A transaction must have a start condition: without one it has no moment
    // at which to begin.
    [Fact]
    public void Start_Missing_IsRejected()
    {
        AssertRejected(Valid() with { Start = null }, "$.Start");
    }

    // Overclock is one of the intervals the station's protocol reads at and
    // reaches the program as written; absent, the program has none and the
    // protocol hears its start its own way. A free interval would let a file
    // ask the PLC for a read every millisecond. Tried with the test
    // protocol's three, and with no overclock.
    [Theory]
    [InlineData(10)]
    [InlineData(20)]
    [InlineData(40)]
    [InlineData(null)]
    public void Overclock_OfAnAllowedInterval_ReachesTheProgram(int? overclock)
    {
        ProgramParseResult result = Parse(Valid() with { Overclock = overclock });

        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        Assert.Equal(overclock, result.Program.OverclockMs);
    }

    // Any other interval is refused with its own code, at the overclock's
    // path, naming the protocol's intervals: an interval quietly rounded to
    // an allowed one would load the PLC more or less than the file says.
    // Tried with 0, 1, 7, 100, -10, and 5 and 50, which another protocol
    // reads at but not the test one.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(100)]
    [InlineData(-10)]
    [InlineData(5)]
    [InlineData(50)]
    public void Overclock_OfAnyOtherInterval_IsRejected(int overclock)
    {
        ProgramParseResult result = Parse(Valid() with { Overclock = overclock });

        Assert.False(result.Succeeded);
        ConfigurationError error = Assert.Single(result.Errors);
        Assert.Equal(("$.Overclock", ProgramCodes.ProgramOverclockNotAllowed), (error.Path, error.Code));
        Assert.Equal("10, 20, 40", error.Values!["allowed"]);
    }

    // A protocol that reads no tag at an interval of its own refuses every
    // Overclock with a code that says so, not with an empty list of
    // intervals; with no protocol known the interval is unread, as the
    // length of an array is. Risk: an Overclock a protocol cannot honour
    // passing silently, or a draft whose "plc" part is being written refused
    // against intervals no protocol of its set. Tried with 10 against each.
    [Fact]
    public void Overclock_WithoutIntervals_IsNotOffered_AndWithoutAProtocol_IsUnread()
    {
        ProgramParseResult Read(PlcRules rules) => ProgramParser.Parse(
            Valid() with { Overclock = 10 }, rules, ParameterRules.Of(TestParameterTypes.Instance), Defaults, "$");

        ConfigurationError error = Assert.Single(Read(new PlcRules(TestController.Instance, TestProtocol.MaxArrayLength, overclockIntervals: [])).Errors);
        Assert.Equal(("$.Overclock", ProgramCodes.ProgramOverclockNotOffered), (error.Path, error.Code));
        Assert.True(Read(new PlcRules(TestController.Instance, mostArrayElements: null, overclockIntervals: null)).Succeeded);
    }

    // An event is a moment, not a state, so "not an edge" has no meaning and
    // is refused rather than guessed at.
    [Fact]
    public void Event_UnderANot_IsRejected()
    {
        ConditionConfig start = new(Not: new ConditionConfig(Event: new EventConfig(new TagConfig(Node("Trigger"), "Flag"), EventKind.RisingEdge)));

        AssertRejected(Valid() with { Start = start }, "$.Start.Not.Event");
    }

    // A start condition nests only up to a ceiling, so a hand-written or
    // generated file cannot build a condition too deep to evaluate safely:
    // the deepest nesting the ceiling allows is accepted, one level more is
    // refused, and shallow nesting stays accepted.
    [Theory]
    [InlineData(1, true)]
    [InlineData(ProgramParser.MaxConditionDepth - 1, true)]
    [InlineData(ProgramParser.MaxConditionDepth, false)]
    public void Condition_NestingUpToTheCeilingIsAccepted_BeyondItRejected(int wrappings, bool accepted)
    {
        ConditionConfig condition = Trigger();
        for (int level = 0; level < wrappings; level++)
        {
            condition = new ConditionConfig(All: [condition]);
        }

        Assert.Equal(accepted, Parse(Valid() with { Start = condition }).Succeeded);
    }

    // A start condition holds only up to a ceiling of blocks, so a file
    // cannot build one too large to watch: a condition with exactly the
    // ceiling of blocks (the wrapping block counts) is accepted and one more
    // is refused.
    [Theory]
    [InlineData(ProgramParser.MaxConditionBlocks - 1, true)]
    [InlineData(ProgramParser.MaxConditionBlocks, false)]
    public void Condition_BlocksUpToTheCeilingAreAccepted_BeyondItRejected(int leaves, bool accepted)
    {
        ConditionConfig wide = new(Any: [.. Enumerable.Repeat(Trigger(), leaves)]);

        Assert.Equal(accepted, Parse(Valid() with { Start = wide }).Succeeded);
    }

    // A condition block is exactly one of All, Any, Not, Compare or Event;
    // two at once would leave it unclear which one the engine evaluates.
    [Fact]
    public void Condition_NamingTwoThingsAtOnce_IsRejected()
    {
        ConditionConfig both = Trigger() with { Any = [Trigger()] };

        AssertRejected(Valid() with { Start = both }, "$.Start");
    }

    // A comparison must be one the tag can answer: ordering operators only on
    // numbers, and the compared value a valid, non-empty literal of the tag's
    // type; otherwise the condition could never be evaluated or would compare
    // against nothing.
    [Theory]
    [InlineData("Flag", ComparisonOperator.Greater, "true", "$.Start.Compare.Is")]
    [InlineData("Small", ComparisonOperator.Equal, "uno", "$.Start.Compare.Value")]
    [InlineData("Small", ComparisonOperator.Equal, "", "$.Start.Compare.Value")]
    public void Comparison_ThatCannotHold_IsRejected(string typeName, ComparisonOperator comparison, string value, string path)
    {
        ConditionConfig start = new(Compare: new CompareConfig(new TagConfig(Node("Trigger"), typeName), comparison, value));

        AssertRejected(Valid() with { Start = start }, path);
    }

    // An edge watches a bit going up or down, so it is only allowed on a Bool
    // tag; on another type the file is refused rather than guessing what an
    // edge of a number means.
    [Fact]
    public void Edge_OnSomethingOtherThanABit_IsRejected()
    {
        ConditionConfig start = new(Event: new EventConfig(new TagConfig(Node("Trigger"), "Small"), EventKind.RisingEdge));

        AssertRejected(Valid() with { Start = start }, "$.Start.Event.Is");
    }

    // A missing end block is a warning and not an error: the program stands,
    // but nothing tells the PLC that the run is over or went wrong, which
    // is worth flagging without refusing the file.
    [Fact]
    public void End_Missing_IsAWarning_AndTheProgramStands()
    {
        ProgramParseResult result = Parse(Valid() with { End = null });

        Assert.True(result.Succeeded);
        Assert.Null(result.Program.End);
        Assert.Contains(result.Warnings, warning => warning.Path == "$.End");
    }

    // An end block that gives the PLC no answer tag at all is flagged like a
    // missing end: the program stands but nothing tells the PLC the run is
    // over or went wrong.
    [Fact]
    public void End_ThatAnswersNothing_IsAWarning()
    {
        ProgramParseResult result = Parse(Valid() with { End = new EndConfig() });

        Assert.True(result.Succeeded);
        Assert.Contains(result.Warnings, warning => warning.Path == "$.End");
    }

    // Error codes run past 32767 (the internal one is 90001), so the tag that
    // receives them must be at least 32 bits wide; a narrower one is refused
    // rather than handed a code it cannot hold.
    [Fact]
    public void ErrorCode_NarrowerThan32Bits_IsRejected()
    {
        EndConfig end = Valid().End! with { ErrorCode = new TagConfig(Node("ErrorCode"), "Small") };

        AssertRejected(Valid() with { End = end }, "$.End.ErrorCode.Type");
    }

    // The answer tags of the end block must be on distinct nodes: two answers
    // written to one node would overwrite each other and the PLC would read
    // the wrong one.
    [Fact]
    public void Answers_OnTheSameNode_AreRejected()
    {
        EndConfig end = Valid().End! with { Error = new TagConfig(Node("Done"), "Flag") };

        AssertRejected(Valid() with { End = end }, "$.End");
    }

    // A reset must say the value to put back; without it the engine would
    // have to guess, and a wrong guess would clear or trigger a request on
    // the PLC.
    [Fact]
    public void Reset_WithoutAValue_IsRejected()
    {
        EndConfig end = Valid().End! with { Reset = [new ResetConfig(Node("Trigger"), "Small")] };

        AssertRejected(Valid() with { End = end }, "$.End.Reset[0].Value");
    }

    // A variable can start only from a value that can be written as a literal
    // of its type; a type with no literal is refused rather than starting
    // from an undefined value.
    [Fact]
    public void Variable_OfATypeWithNoLiteralYet_IsRejected()
    {
        TransactionConfig config = Valid() with { Variables = [.. Valid().Variables!, new VariableConfig("Quando", "Day")] };

        AssertRejected(config, "$.Variables[1].Initial");
    }

    // A transaction holds at most a fixed number of blocks, so a file cannot
    // grow without bound: exactly the ceiling is accepted and one block over
    // it is refused. A ceiling that refused its own limit would turn away
    // files the rule allows.
    [Theory]
    [InlineData(ProgramParser.MaxSteps, true)]
    [InlineData(ProgramParser.MaxSteps + 1, false)]
    public void Blocks_AtTheCeilingAreAccepted_BeyondItRejected(int count, bool accepted)
    {
        StepConfig set = new(Set: new SetStepConfig("Esito", Value: "true"));
        TransactionConfig config = Valid() with { Steps = [.. Enumerable.Repeat(set, count)] };

        ProgramParseResult result = Parse(config);

        Assert.Equal(accepted, result.Succeeded);
        Assert.Equal(!accepted, result.Errors.Any(error => error.Path == "$.Steps"));
    }

    // A transaction holds at most a fixed number of variables: exactly the
    // ceiling is accepted and one over it is refused, so the limit is neither
    // off by one against the files it allows nor missing.
    [Theory]
    [InlineData(ProgramParser.MaxVariables, true)]
    [InlineData(ProgramParser.MaxVariables + 1, false)]
    public void Variables_AtTheCeilingAreAccepted_BeyondItRejected(int count, bool accepted)
    {
        TransactionConfig config = Valid() with
        {
            Variables = [.. Enumerable.Range(0, count).Select(index => new VariableConfig($"V{index}", "Flag"))]
        };

        ProgramParseResult result = Parse(config);

        Assert.Equal(accepted, !result.Errors.Any(error => error.Path == "$.Variables"));
    }

    // The longest a run lasts is the clearing of the last answer, every
    // block's timeout and the answer, each written with the station's write
    // timeout. A minute is already far beyond what a line tolerates, and it
    // keeps a shutdown well inside what the service manager allows before it
    // kills.
    [Fact]
    public void LongestRun_UpToAMinute_IsAccepted()
    {
        Assert.True(Parse(WithStep(1, Execute(timeoutMs: ExecuteFillingTheMinute()))).Succeeded);
    }

    // One millisecond past the minute is already too long: the ceiling is
    // exact, not approximate.
    [Fact]
    public void LongestRun_BeyondAMinute_IsRejected()
    {
        AssertRejected(WithStep(1, Execute(timeoutMs: ExecuteFillingTheMinute() + 1)), "$");
    }

    // The longest run is checked even when the procedures' parameters'
    // types are not read, over the blocks that are: a draft whose database
    // is not written yet still shows a run already too long without its
    // procedures. Risk: such a draft hiding a mistake until its database is
    // written.
    [Fact]
    public void LongestRun_WithTheTypesUnread_IsStillChecked()
    {
        ReadStepConfig read = Valid().Steps![0].Read!;
        TransactionConfig config = WithStep(0, new StepConfig(Read: read with { TimeoutMs = (int)ProgramParser.MaxRun.TotalMilliseconds }));

        ConfigurationError error = Assert.Single(ParseUntyped(config).Errors);

        Assert.Equal(("$", ProgramCodes.ProgramRunTooLong), (error.Path, error.Code));
    }

    // A transaction names at most 4096 tags, its reads and writes together,
    // and one more is refused with its own code; an array tag counts as one
    // whatever its elements. Single tags cost a node each, and a table larger
    // than that belongs in an array tag; an array counted by its elements
    // would refuse the form that moves a table fastest. Tried with 2 tags
    // read and 4094 or 4095 written, then with 4093 written and a third tag
    // read, an array of the most elements its protocol carries.
    [Theory]
    [InlineData(4094, false, true)]
    [InlineData(4095, false, false)]
    [InlineData(4093, true, true)]
    public void Tags_UpToTheCeiling_AreAccepted_ArraysCountingOne(int written, bool arrayRead, bool accepted)
    {
        WriteTagConfig[] tags = [.. Enumerable.Range(0, written).Select(i => new WriteTagConfig(Node($"Out{i}"), "Flag", Value: "true"))];
        TransactionConfig config = arrayRead
            ? WithArrayRead(new ReadTagConfig("Tabella", Node("Tabella"), "Count", Elements: TestProtocol.MaxArrayLength))
            : Valid();
        List<StepConfig> steps = [.. config.Steps!];
        steps[4] = new StepConfig(Write: new WriteStepConfig(null, tags));

        ProgramParseResult result = Parse(config with { Steps = steps });

        Assert.Equal(4096, ProgramParser.MaxTags);
        Assert.Equal(accepted, result.Succeeded);
        Assert.Equal(!accepted, result.Errors.Any(error => error.Code == ProgramCodes.ProgramTooManyTags));
    }

    // A block's timeout must be positive; a timeout of zero would expire at
    // once and fail every run, and a negative one would be taken for a
    // wait that never ends or one already over.
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-8000)]
    public void Timeout_NotPositive_IsRejected(int timeoutMs)
    {
        AssertRejected(WithStep(1, Execute(timeoutMs: timeoutMs)), "$.Steps[1].Execute.TimeoutMs");
    }

    // Thousands of values travel as one JSON parameter each way: a named read
    // is a packet, a text output can become one, and a write takes its values
    // from a packet by key.
    [Fact]
    public void Packets_GoToAProcedureAndComeBackToTheTags()
    {
        StepConfig execute = new(Execute: new ExecuteStepConfig(
            "dbo.Registra",
            [new ProcedureInputConfig("Dati", "text", FromPacket: "Dati pezzo")],
            [new ProcedureOutputConfig("Esito", "text", ToPacket: "Esito")]));
        StepConfig write = new(Write: new WriteStepConfig(
            "Esito",
            [new WriteTagConfig(Node("Allowed"), "Flag", From: "Allowed"), new WriteTagConfig(Node("Codice"), "Count", From: "Codice")],
            FromPacket: "Esito"));

        ProgramParseResult result = Parse(Valid() with { Variables = [], Steps = [Valid().Steps![0], execute, write] });

        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        ExecuteStep step = Assert.IsType<ExecuteStep>(result.Program.Steps[1]);
        Assert.Equal(new FromPacket("Dati pezzo"), Assert.Single(step.Inputs).Source);
        Assert.Equal("Esito", Assert.Single(step.Outputs).ToPacket);
        WriteStep written = Assert.IsType<WriteStep>(result.Program.Steps[2]);
        Assert.Equal(("Esito", new FromData("Codice")), (written.FromPacket, written.Tags[1].Source));

        // Data that reached the procedure inside a packet were used.
        Assert.DoesNotContain(result.Warnings, warning => warning.Message.Contains("never used", StringComparison.Ordinal));
    }

    // A name is the same with or without blanks around it, where it is given
    // and where it is used: a tag read, a variable declared, a variable set
    // and a packet's key. Risk: a value no block below can name, or two
    // variables that look the same to whoever reads the station.
    [Fact]
    public void ANameWithBlanksAroundIt_IsThatName()
    {
        StepConfig read = new(Read: new ReadStepConfig("Dati", [new ReadTagConfig(" Pezzo ", Node("Pezzo"), "Count")]));
        StepConfig write = new(Write: new WriteStepConfig(null, [new WriteTagConfig(Node("Uscita"), "Count", From: "Pezzo")], FromPacket: "Dati"));
        StepConfig set = new(Set: new SetStepConfig(" Esito ", Value: "true"));

        ProgramParseResult result = Parse(Valid() with { Variables = [new VariableConfig("Esito ", "Flag")], Steps = [read, write, set] });

        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        Assert.Equal("Esito", Assert.Single(result.Program.Variables).Name);
        Assert.Equal(new FromData("Pezzo"), Assert.Single(Assert.IsType<WriteStep>(result.Program.Steps[1]).Tags).Source);
        AssertRejected(Valid() with { Variables = [new VariableConfig("Esito", "Flag"), new VariableConfig(" Esito", "Flag")] }, "$.Variables");
    }

    // A packet can be used only if a block above makes it, by a named read or
    // a procedure's output; a name no block makes would give the procedure
    // nothing at run time.
    [Fact]
    public void Packet_ThatNoBlockAboveMakes_IsRejected()
    {
        StepConfig execute = new(Execute: new ExecuteStepConfig("dbo.Registra", [new ProcedureInputConfig("Dati", "text", FromPacket: "Nessuno")], []));

        AssertRejected(WithStep(1, execute), "$.Steps[1].Execute.Inputs[0].FromPacket");
    }

    // A packet goes to the procedure as one JSON object, so the parameter
    // must be text; any other type is refused.
    [Fact]
    public void Packet_IntoAParameterThatIsNotText_IsRejected()
    {
        StepConfig execute = new(Execute: new ExecuteStepConfig("dbo.Registra", [new ProcedureInputConfig("Dati", "whole", FromPacket: "Dati pezzo")], []));

        AssertRejected(WithStep(1, execute), "$.Steps[1].Execute.Inputs[0].Type");
    }

    // A packet into a text of fixed size works until the day the packet grows
    // past it, so it runs but carries a warning, rather than failing on the
    // line months later unannounced.
    [Fact]
    public void Packet_IntoASizedText_IsAWarning()
    {
        StepConfig execute = new(Execute: new ExecuteStepConfig("dbo.Registra", [new ProcedureInputConfig("Dati", "text(4000)", FromPacket: "Dati pezzo")], []));

        ProgramParseResult result = Parse(Valid() with { Steps = [Valid().Steps![0], execute], Variables = [] });

        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        Assert.Contains(result.Warnings, warning => warning.Path == "$.Steps[1].Execute.Inputs[0].Type");
    }

    // A packet a read made is known, so a key it lacks is caught before the
    // program is applied, not in the plant.
    [Theory]
    [InlineData("Manca", "Count")]
    [InlineData("OrderId", "Note")]
    public void Write_FromAKnownPacket_WithAKeyItLacksOrCannotFit_IsRejected(string key, string typeName)
    {
        StepConfig write = new(Write: new WriteStepConfig(
            null,
            [new WriteTagConfig(Node("Uscita"), typeName, typeName == "Note" ? 20 : null, From: key)],
            FromPacket: "Dati pezzo"));

        AssertRejected(Valid() with { Steps = [.. Valid().Steps!, write] }, "$.Steps[5].Write.Tags[0].From");
    }

    // An output is either a datum or becomes a packet, not both; naming both
    // leaves it unclear where the value goes.
    [Fact]
    public void Output_ThatIsBothADatumAndAPacket_IsRejected()
    {
        StepConfig execute = new(Execute: new ExecuteStepConfig(
            "dbo.Controlla",
            [new ProcedureInputConfig("OrderId", "whole", "OrderId")],
            [new ProcedureOutputConfig("Esito", "text", To: "Esito2", ToPacket: "Esito")]));

        AssertRejected(WithStep(1, execute), "$.Steps[1].Execute.Outputs[0]");
    }

    // A packet name is made once; a second block under the same name would
    // silently replace the first for the blocks below.
    [Fact]
    public void Packet_NameUsedTwice_IsRejected()
    {
        StepConfig again = new(Read: new ReadStepConfig("Dati pezzo", [new ReadTagConfig("Altro", Node("Altro"), "Small")]));

        AssertRejected(Valid() with { Steps = [.. Valid().Steps!.Take(1), again, .. Valid().Steps!.Skip(1)] }, "$.Steps[1].Read.Name");
    }

    // A text tag declared longer than its controller's type holds cannot
    // exist on the PLC, so declaring one is a mistake wherever it appears,
    // and the refusal names the controller and its ceiling; tried at the
    // test controller's 100 characters and one past. Risk: a station that
    // validates and then fails on every read of the tag.
    [Theory]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public void TextTag_LongerThanItsControllersTypeHolds_IsRejected(int maxLength, bool accepted)
    {
        TransactionConfig config = WithStep(0, new StepConfig(Read: new ReadStepConfig(null,
        [
            new ReadTagConfig("OrderId", Node("OrderId"), "Count"),
            new ReadTagConfig("StationId", Node("StationId"), "Count"),
            new ReadTagConfig("Note", Node("Note"), "Note", maxLength)
        ])));

        ProgramParseResult result = Parse(config);

        ConfigurationError? refusal = result.Errors.SingleOrDefault(error => error.Path == "$.Steps[0].Read.Tags[2].MaxLength");
        if (accepted)
        {
            Assert.Null(refusal);
        }
        else
        {
            Assert.NotNull(refusal);
            Assert.Equal(ProgramCodes.LengthTooLong, refusal.Code);
            Assert.Equal("Test", refusal.Values?["controller"]);
            Assert.Equal(100, refusal.Values?["max"]);
        }
    }

    // A tag its controller does not write that way is refused with how that
    // controller writes one, and names the controller; tried with a Siemens
    // tag handed to the test controller. Risk: a refusal that speaks of
    // another kind of PLC than the station's, or a station validated by
    // Siemens' rules whatever its controller.
    [Fact]
    public void Tag_ItsControllerDoesNotWrite_IsRejectedWithItsForm()
    {
        TransactionConfig config = WithStep(0, new StepConfig(Read: new ReadStepConfig(null,
        [
            new ReadTagConfig("OrderId", "\"DB\".\"OrderId\"", "Count"),
            new ReadTagConfig("StationId", Node("StationId"), "Count")
        ])));

        ProgramParseResult result = Parse(config);

        ConfigurationError refusal = Assert.Single(result.Errors, error => error.Path == "$.Steps[0].Read.Tags[0].Address");
        Assert.Equal(ProgramCodes.AddressInvalid, refusal.Code);
        Assert.Equal("Test", refusal.Values?["controller"]);
        Assert.Equal("Area/Tag", refusal.Values?["form"]);
    }

    // A file can hold [null] in any list; that is a mistake to report, never
    // a reason for the validator itself to fail.
    public static TheoryData<string, string> ListsWithAHole => new()
    {
        { "read tag", "$.Steps[0].Read.Tags[0]" },
        { "write tag", "$.Steps[4].Write.Tags[0]" },
        { "input", "$.Steps[1].Execute.Inputs[0]" },
        { "output", "$.Steps[1].Execute.Outputs[0]" },
        { "variable", "$.Variables[0]" },
        { "reset", "$.End.Reset[0]" },
    };

    // A null entry in any list of the file is reported as an error at its own
    // position and never makes the validator itself fail; the studio holds
    // incomplete drafts and must be able to point at the gap.
    [Theory]
    [MemberData(nameof(ListsWithAHole))]
    public void AnEmptyEntryInAList_IsReportedWhereItIs(string list, string path)
    {
        TransactionConfig valid = Valid();
        TransactionConfig config = list switch
        {
            "read tag" => WithStep(0, new StepConfig(Read: new ReadStepConfig(null, [null!]))),
            "write tag" => WithStep(4, new StepConfig(Write: new WriteStepConfig(null, [null!]))),
            "input" => WithStep(1, new StepConfig(Execute: new ExecuteStepConfig("dbo.Controlla", [null!], []))),
            "output" => WithStep(1, new StepConfig(Execute: new ExecuteStepConfig("dbo.Controlla", [], [null!]))),
            "variable" => valid with { Variables = [null!] },
            _ => valid with { End = valid.End! with { Reset = [null!] } },
        };

        ProgramParseResult result = Parse(config);

        Assert.Contains(result.Errors, error => error.Path == path);
    }

    // With no protocol known, the length of an array is unread, as a
    // parameter's type is with no provider: neither its elements nor its
    // Start are checked against a ceiling, while a Start without Elements is
    // still refused. Tried with 0 and one past the test protocol's ceiling,
    // a Start past it, and a Start alone. Risk: a draft whose "plc" part is
    // being written refused against a ceiling no protocol of its set.
    [Fact]
    public void WithNoProtocol_TheLengthOfAnArray_IsUnread()
    {
        PlcRules unread = new PlcRules(TestController.Instance, mostArrayElements: null, overclockIntervals: null);
        ProgramParseResult Read(int? elements, int? start) => ProgramParser.Parse(
            WithArrayRead(new ReadTagConfig("Pesi", Node("Pesi"), "Ratio", Elements: elements, Start: start)),
            unread,
            ParameterRules.Of(TestParameterTypes.Instance),
            Defaults,
            "$");

        Assert.True(Read(0, null).Succeeded);
        Assert.True(Read(TestProtocol.MaxArrayLength + 1, int.MaxValue).Succeeded);
        Assert.Equal(["$.Steps[0].Read.Tags[2].Start"], Read(null, 2).Errors.Select(error => error.Path));
    }

    private static readonly PlcRules Tags = new PlcRules(TestController.Instance, TestProtocol.MaxArrayLength, TestProtocol.Intervals);

    private static ProgramParseResult Parse(TransactionConfig config) => ProgramParser.Parse(config, Tags, ParameterRules.Of(TestParameterTypes.Instance), Defaults, "$");

    // The timeout for the execute block at index 1 that brings the valid
    // program's longest run to exactly the ceiling.
    private static int ExecuteFillingTheMinute()
    {
        TransactionProgram program = Parse(Valid()).Program!;
        TimeSpan others = program.Steps.Where((_, index) => index != 1).Aggregate(TimeSpan.Zero, (sum, step) => sum + step.Timeout);
        return (int)(ProgramParser.MaxRun - others - (2 * Defaults.Write)).TotalMilliseconds;
    }

    // Without the types of the station's database a program is checked for
    // every rule they do not decide, and no program comes of it: a valid one
    // has no error, a type written for a parameter is not read, and a datum
    // nobody gave a value is still refused. Risk: a program built without
    // its procedures' types, or a draft whose database is not written yet
    // reporting its types as mistakes or hiding its other ones.
    [Fact]
    public void WithoutTheDatabasesTypes_TheRestIsChecked_AndNoProgramComesOfIt()
    {
        ProgramParseResult valid = ParseUntyped(Valid());
        ProgramParseResult unread = ParseUntyped(WithStep(1, Execute(inputType: "nothing a database writes")));
        ProgramParseResult ghost = ParseUntyped(WithStep(1, Execute(from: "Ghost")));

        Assert.Equal((false, 0), (valid.Succeeded, valid.Errors.Count));
        Assert.Equal((false, 0), (unread.Succeeded, unread.Errors.Count));
        ConfigurationError error = Assert.Single(ghost.Errors);
        Assert.Equal(("$.Steps[1].Execute.Inputs[0].From", ProgramCodes.SourceNoValue), (error.Path, error.Code));
    }

    // Without the database's types an output still lands where it says: in
    // a declared variable of any type, since its kind is not known, or as a
    // packet a block below passes on; a packet nobody made is still refused.
    // Risk: a draft refused for a variable the output may well fit, or the
    // mistakes of its packets hidden until its database is written.
    [Fact]
    public void WithoutTheDatabasesTypes_AnOutputFillsAVariableOrAPacket()
    {
        StepConfig gives = new(Execute: new ExecuteStepConfig(
            "dbo.Dai",
            [],
            [new ProcedureOutputConfig("Testo", "unread", To: "Esito"), new ProcedureOutputConfig("Pacco", "unread", ToPacket: "P")]));
        TransactionConfig Taking(string packet) => Valid() with
        {
            Steps =
            [
                Valid().Steps![0],
                gives,
                new StepConfig(Execute: new ExecuteStepConfig("dbo.Prendi", [new ProcedureInputConfig("Pacco", "unread", FromPacket: packet)], [])),
                .. Valid().Steps!.Skip(1)
            ]
        };

        ProgramParseResult taken = ParseUntyped(Taking("P"));
        ProgramParseResult missing = ParseUntyped(Taking("Nope"));

        Assert.Empty(taken.Errors);
        ConfigurationError error = Assert.Single(missing.Errors);
        Assert.Equal(("$.Steps[2].Execute.Inputs[0].FromPacket", ProgramCodes.PacketUnknown), (error.Path, error.Code));
    }

    private static ProgramParseResult ParseUntyped(TransactionConfig config) => ProgramParser.Parse(config, Tags, ParameterRules.Unread, Defaults, "$");

    // A variable names one of its controller's types, as a tag does through
    // the same reading: one left out is refused as a missing value, and one
    // the controller does not have under the controller's own code, never
    // read as some type by default. Risk: a variable read as a bit because
    // its type was forgotten, or a type of another controller taken for one
    // of this.
    [Theory]
    [InlineData(null, FieldCodes.ValueRequired)]
    [InlineData("", FieldCodes.ValueRequired)]
    [InlineData("DInt", TestTypes.TypeUnknown)]
    public void AVariableWithoutATypeOfItsController_IsRejected(string? type, string code)
    {
        ProgramParseResult result = Parse(Valid() with { Variables = [new VariableConfig("Esito", type)] });

        Assert.Contains(result.Errors, error => (error.Path, error.Code) == ("$.Variables[0].Type", code));
    }

    // A start condition that cannot be read is refused with the code of what
    // is wrong, at the place it is written: a condition left out of a list, a
    // combination with no condition in it (All and Any each at their own
    // path), a start condition left out altogether (its own code, not the
    // one of a missing part), a comparison without its operator or an event
    // without its kind (never read as the enum's first member), a tag left
    // out and a tag with no address. Risk: a refusal that names nothing, so
    // the editor cannot say what to fix, or a forgotten operator that starts
    // runs as Equal.
    [Theory]
    [InlineData("missingPart", "$.Start.All[0]", ProgramCodes.ConditionMissing)]
    [InlineData("emptyAll", "$.Start.All", ProgramCodes.ConditionEmptyCombination)]
    [InlineData("emptyAny", "$.Start.Any", ProgramCodes.ConditionEmptyCombination)]
    [InlineData("noStart", "$.Start", ProgramCodes.ProgramStartMissing)]
    [InlineData("noComparison", "$.Start.Compare.Is", ProgramCodes.ConditionComparisonMissing)]
    [InlineData("noEventKind", "$.Start.Event.Is", ProgramCodes.ConditionEventKindMissing)]
    [InlineData("noTag", "$.Start.Compare.Tag", ProgramCodes.MissingTag)]
    [InlineData("noAddress", "$.Start.Compare.Tag.Address", ProgramCodes.AddressMissing)]
    [InlineData("blankAddress", "$.Start.Compare.Tag.Address", ProgramCodes.AddressMissing)]
    public void Condition_ThatCannotBeRead_IsRefusedWithTheCodeOfWhatIsWrong(string wrong, string path, string code)
    {
        ConditionConfig? start = wrong switch
        {
            "missingPart" => new ConditionConfig(All: [null!]),
            "emptyAll" => new ConditionConfig(All: []),
            "emptyAny" => new ConditionConfig(Any: []),
            "noStart" => null,
            "noComparison" => new ConditionConfig(Compare: new CompareConfig(new TagConfig(Node("Trigger"), "Small"), null, "1")),
            "noEventKind" => new ConditionConfig(Event: new EventConfig(new TagConfig(Node("Trigger"), "Flag"), null)),
            "noTag" => new ConditionConfig(Compare: new CompareConfig(null, ComparisonOperator.Equal, "1")),
            "noAddress" => new ConditionConfig(Compare: new CompareConfig(new TagConfig(null, "Small"), ComparisonOperator.Equal, "1")),
            _ => new ConditionConfig(Compare: new CompareConfig(new TagConfig("  ", "Small"), ComparisonOperator.Equal, "1"))
        };

        AssertRefusedWith(Valid() with { Start = start }, path, code);
    }

    // The nesting ceiling of a start condition counts every level, a Not as
    // much as an All or an Any: the deepest nesting the ceiling allows is
    // accepted under Not wrappers too, and one level more is refused. Risk: a
    // chain of Not that no ceiling stops, too deep to evaluate safely.
    [Theory]
    [InlineData(1, true)]
    [InlineData(ProgramParser.MaxConditionDepth - 1, true)]
    [InlineData(ProgramParser.MaxConditionDepth, false)]
    public void Condition_NestingUnderNot_IsBoundedLikeAnyOtherNesting(int wrappings, bool accepted)
    {
        ConditionConfig condition = Trigger();
        for (int level = 0; level < wrappings; level++)
        {
            condition = new ConditionConfig(Not: condition);
        }

        Assert.Equal(accepted, Parse(Valid() with { Start = condition }).Succeeded);
    }

    // An input that takes its value from a packet takes nothing else: a datum
    // (From), a fixed value (Value) or both beside it are refused with the
    // code that says one of them. Risk: a parameter with two sources, of
    // which the engine would silently use one.
    [Theory]
    [InlineData("OrderId", null)]
    [InlineData(null, "2")]
    [InlineData("OrderId", "2")]
    public void PacketInput_WithAnotherSourceBesideIt_IsRefused(string? from, string? value)
    {
        StepConfig execute = new(Execute: new ExecuteStepConfig("dbo.Registra", [new ProcedureInputConfig("Dati", "text", from, value, FromPacket: "Dati pezzo")], []));

        AssertRefusedWith(WithStep(1, execute), "$.Steps[1].Execute.Inputs[0]", ProgramCodes.ExecuteInputOneOf);
    }

    // A write from a packet gives each tag only the key it takes (From): a
    // tag with a fixed value beside its key, or with no key, is refused with
    // its own code. Risk: a value written to the PLC that no one chose, or a
    // key read from nothing.
    [Theory]
    [InlineData("OrderId", "3")]
    [InlineData(null, null)]
    [InlineData("  ", null)]
    [InlineData(null, "3")]
    public void WriteFromAPacket_WithAFixedValueOrNoKey_IsRefused(string? key, string? value)
    {
        StepConfig write = new(Write: new WriteStepConfig(null, [new WriteTagConfig(Node("Uscita"), "Count", From: key, Value: value)], FromPacket: "Dati pezzo"));

        AssertRefusedWith(Valid() with { Steps = [.. Valid().Steps!, write] }, "$.Steps[5].Write.Tags[0].From", ProgramCodes.WritePacketKeyOnly);
    }

    // A text tag declares a length above zero, the one the PLC declares: zero
    // and a negative number are refused as a missing length, as much as no
    // length at all. Risk: a text tag of no characters, which would read and
    // write nothing while looking configured.
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(null)]
    public void TextTag_WithoutALengthAboveZero_IsRefused(int? maxLength)
    {
        TransactionConfig config = WithArrayRead(new ReadTagConfig("Note", Node("Note"), "Note", maxLength));

        AssertRefusedWith(config, "$.Steps[0].Read.Tags[2].MaxLength", ProgramCodes.LengthMissing);
    }

    // The longest run counts the answer's time as often as the end writes
    // to the PLC: twice for an end that answers (the answer is cleared before
    // the first block and written after the last), once for one that only
    // resets, not at all for one that does neither. Tried with the blocks
    // filling the minute exactly, and a millisecond over. Risk: a run that
    // runs past the minute because a part of it was not counted, or one
    // refused for time it does not take.
    [Theory]
    [InlineData("answers", 2)]
    [InlineData("resets", 1)]
    [InlineData("nothing", 0)]
    public void LongestRun_CountsTheAnswerTheEndWrites(string kind, int writes)
    {
        EndConfig end = kind switch
        {
            "answers" => new EndConfig(Done: new TagConfig(Node("Done"), "Flag")),
            "resets" => new EndConfig(Reset: [new ResetConfig(Node("Trigger"), "Small", Value: "0")]),
            _ => new EndConfig()
        };
        TransactionProgram program = Parse(Valid()).Program!;
        TimeSpan others = program.Steps.Where((_, index) => index != 1).Aggregate(TimeSpan.Zero, (sum, step) => sum + step.Timeout);
        int filling = (int)(ProgramParser.MaxRun - others - (writes * Defaults.Write)).TotalMilliseconds;

        Assert.True(Parse(WithStep(1, Execute(timeoutMs: filling)) with { End = end }).Succeeded);
        AssertRefusedWith(WithStep(1, Execute(timeoutMs: filling + 1)) with { End = end }, "$", ProgramCodes.ProgramRunTooLong);
    }

    // An end block answers the PLC if it gives any one of its four answers,
    // whichever it is, alone: Done, Error, ErrorCode or ErrorMessage. Risk: an
    // end that does answer flagged as one that tells the PLC nothing, or its
    // answer left out of what the run writes.
    [Theory]
    [InlineData("Done")]
    [InlineData("Error")]
    [InlineData("ErrorCode")]
    [InlineData("ErrorMessage")]
    public void End_GivingOneAnswerAlone_Answers(string which)
    {
        EndConfig end = which switch
        {
            "Done" => new EndConfig(Done: new TagConfig(Node("Done"), "Flag")),
            "Error" => new EndConfig(Error: new TagConfig(Node("Error"), "Flag")),
            "ErrorCode" => new EndConfig(ErrorCode: new TagConfig(Node("ErrorCode"), "Count")),
            _ => new EndConfig(ErrorMessage: new TagConfig(Node("ErrorMessage"), "Note", 100))
        };

        ProgramParseResult result = Parse(Valid() with { End = end });

        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        Assert.True(result.Program.End!.Answers);
        Assert.DoesNotContain(result.Warnings, warning => warning.Path == "$.End");
    }

    private static void AssertRefusedWith(TransactionConfig config, string path, string code)
    {
        ProgramParseResult result = Parse(config);

        Assert.False(result.Succeeded);
        Assert.Contains(result.Errors, error => (error.Path, error.Code) == (path, code));
    }

    private static void AssertRejected(TransactionConfig config, string path)
    {
        ProgramParseResult result = Parse(config);

        Assert.False(result.Succeeded);
        Assert.Contains(result.Errors, error => error.Path == path);
    }

    // Two answers on one tag are refused, and the refusal names the tag as the
    // station writes it. Tried with Done and Error on one address. Risk: an
    // error showing a form the person did not write, so they cannot find it
    // in the file.
    [Fact]
    public void Parse_SameTagForTwoAnswers_NamesItAsTheStationWritesIt()
    {
        TransactionConfig standard = TestProgram.Standard();
        TagConfig done = standard.End!.Done!;

        ProgramParseResult result = ProgramParser.Parse(standard with { End = standard.End with { Error = done } }, Tags, ParameterRules.Of(TestParameterTypes.Instance), TestProgram.Timeouts, "$");

        ConfigurationError error = Assert.Single(result.Errors, each => each.Code == ProgramCodes.DuplicateAddress);
        Assert.Contains(done.Address!, error.Message, StringComparison.Ordinal);
    }

    // An array takes from 1 to the most elements one message of the
    // station's protocol carries, as the protocol says; tried with 0, -1 and
    // one past the test protocol's ceiling refused, 1 and the ceiling
    // accepted. Risk: an empty range the PLC refuses on every run, or an
    // array the protocol cannot carry, found only on the line.
    [Theory]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    [InlineData(TestProtocol.MaxArrayLength + 1, false)]
    [InlineData(1, true)]
    [InlineData(TestProtocol.MaxArrayLength, true)]
    public void ArrayElements_OutsideOneToWhatTheProtocolCarries_AreRejected(int elements, bool accepted)
    {
        TransactionConfig config = WithArrayRead(new ReadTagConfig("Pesi", Node("Pesi"), "Ratio", Elements: elements));

        if (accepted)
        {
            Assert.True(Parse(config).Succeeded, string.Join("; ", Parse(config).Errors));
        }
        else
        {
            AssertRejected(config, "$.Steps[0].Read.Tags[2].Elements");
        }
    }

    // Start belongs to an array and counts from its first element, so it
    // comes with Elements and lies from 0 to the ceiling that keeps the last
    // index an int with the most elements the protocol carries; tried with a
    // Start of 2 without Elements, and with 4 elements a Start of -1 and one
    // past the ceiling. Risk: a Start silently
    // ignored on a single value, a range before the array's first element,
    // or a last index that wraps and fails at every run instead of once
    // when the file is read.
    [Theory]
    [InlineData(null, 2)]
    [InlineData(4, -1)]
    [InlineData(4, int.MaxValue - TestProtocol.MaxArrayLength + 2)]
    public void ArrayStart_WithoutElementsOrOutsideItsRange_IsRejected(int? elements, int start)
    {
        TransactionConfig config = WithArrayRead(new ReadTagConfig("Pesi", Node("Pesi"), "Ratio", Elements: elements, Start: start));

        AssertRejected(config, "$.Steps[0].Read.Tags[2].Start");
    }

    // An array of anything but bytes goes only into an array tag or a packet:
    // never into a parameter, a variable or a single tag, nor a single value
    // into an array tag, nor a fixed value into one. Tried with an array of
    // REAL into a real parameter, a bytes one, a REAL variable and a REAL tag,
    // a DINT into an array tag and the literal "1" for one. Risk: a list of
    // values handed where one value is expected, read as its first element or
    // as nothing.
    [Theory]
    [InlineData("parameter", "$.Steps[1].Execute.Inputs[0].From")]
    [InlineData("bytes parameter", "$.Steps[1].Execute.Inputs[0].From")]
    [InlineData("variable", "$.Steps[2].Set.From")]
    [InlineData("single tag", "$.Steps[4].Write.Tags[0].From")]
    [InlineData("into array", "$.Steps[4].Write.Tags[0].From")]
    [InlineData("literal", "$.Steps[4].Write.Tags[0].Value")]
    public void AnArray_GoesOnlyWhereAnArrayGoes(string where, string path)
    {
        var pesi = new ReadTagConfig("Pesi", Node("Pesi"), "Ratio", Elements: 4);
        TransactionConfig reading = WithArrayRead(pesi);
        List<StepConfig> steps = [.. reading.Steps!];
        steps[where switch { "parameter" or "bytes parameter" => 1, "variable" => 2, _ => 4 }] = where switch
        {
            "parameter" => Execute(from: "Pesi", inputType: "real"),
            "bytes parameter" => Execute(from: "Pesi", inputType: "bytes"),
            "variable" => new StepConfig(Set: new SetStepConfig("Peso", From: "Pesi")),
            "single tag" => new StepConfig(Write: new WriteStepConfig(null, [new WriteTagConfig(Node("Peso"), "Ratio", From: "Pesi")])),
            "into array" => new StepConfig(Write: new WriteStepConfig(null, [new WriteTagConfig(Node("Ordini"), "Count", From: "OrderId", Elements: 4)])),
            _ => new StepConfig(Write: new WriteStepConfig(null, [new WriteTagConfig(Node("Ordini"), "Count", Value: "1", Elements: 4)])),
        };

        AssertRejected(reading with { Variables = [.. reading.Variables!, new VariableConfig("Peso", "Ratio")], Steps = steps }, path);
    }

    // An array of bytes is one binary value, as a varbinary is, and an array
    // goes into an array tag of a type of its kind; tried with 16 bytes into a
    // varbinary(16) parameter and an array of 4 REAL into one of 4 LREAL. Risk:
    // a byte buffer from the PLC refused where a varbinary takes it, or an
    // array refused by a tag of a wider type of its kind.
    [Fact]
    public void BytesIntoVarbinary_AndAnArrayIntoAnArrayTag_AreAccepted()
    {
        TransactionConfig config = Valid() with
        {
            Steps =
            [
                new StepConfig(Read: new ReadStepConfig(null,
                [
                    new ReadTagConfig("Dati", Node("Dati"), "Octet", Elements: 16),
                    new ReadTagConfig("Pesi", Node("Pesi"), "Ratio", Elements: 4)
                ])),
                new StepConfig(Execute: new ExecuteStepConfig("dbo.Registra", [new ProcedureInputConfig("Dati", "bytes(16)", "Dati")], [])),
                new StepConfig(Write: new WriteStepConfig(null, [new WriteTagConfig(Node("Copia"), "Measure", From: "Pesi", Elements: 4)]))
            ]
        };

        Assert.True(Parse(config).Succeeded, string.Join("; ", Parse(config).Errors));
    }

    // Start may be anything from 0 to the ceiling that keeps the last index
    // an int with the most elements the protocol carries, both ends
    // included. Risk: the highest Start a PLC's array allows refused, or a
    // ceiling computed past int that refuses every Start.
    [Theory]
    [InlineData(0)]
    [InlineData(int.MaxValue - TestProtocol.MaxArrayLength + 1)]
    public void ArrayStart_AtEitherEndOfItsRange_IsAccepted(int start)
    {
        TransactionConfig config = WithArrayRead(new ReadTagConfig("Pesi", Node("Pesi"), "Ratio", Elements: TestProtocol.MaxArrayLength, Start: start));

        Assert.True(Parse(config).Succeeded, string.Join("; ", Parse(config).Errors));
    }

    // A transaction with no block between its start and its end is read,
    // whether its list of blocks is left out or empty: it only answers the
    // PLC. Risk: a file without blocks crashing the validator instead of
    // being read.
    [Fact]
    public void ATransactionWithNoBlocks_IsRead()
    {
        TransactionConfig bare = Valid() with { Variables = null };

        Assert.Empty(Parse(bare with { Steps = null }).Program!.Steps);
        Assert.Empty(Parse(bare with { Steps = [] }).Program!.Steps);
    }

    // A block is exactly one of Read, Execute, Set or Write: one left out of
    // the list, one that is none of them and one that is two are each
    // refused at their place with the code that says so. Risk: a block read
    // as whichever kind the validator tries first, or a null in the list
    // crashing it.
    [Theory]
    [InlineData("null")]
    [InlineData("none")]
    [InlineData("two")]
    public void ABlockThatIsNotExactlyOneKind_IsRefused(string wrong)
    {
        StepConfig? block = wrong switch
        {
            "null" => null,
            "none" => new StepConfig(),
            _ => new StepConfig(Read: Valid().Steps![0].Read, Write: Valid().Steps![4].Write)
        };

        AssertRefusedWith(WithStep(2, block!), "$.Steps[2]", ProgramCodes.ProgramBlockNotOneOf);
    }

    // A datum given a value and never used is a warning at the place that
    // gives it, a read's tag at its name, and does not stop the program.
    // Risk: a warning pointing at the variables for a tag read in a block,
    // where the person looks for it in vain.
    [Fact]
    public void ADatumNeverUsed_IsAWarningWhereItIsGiven()
    {
        ProgramParseResult result = Parse(WithArrayRead(new ReadTagConfig("Extra", Node("Extra"), "Count")));

        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        ConfigurationError warning = Assert.Single(result.Warnings);
        Assert.Equal(("$.Steps[0].Read.Tags[2].As", ProgramCodes.ProgramUnusedValue), (warning.Path, warning.Code));
    }

    // A variable declared without an initial value starts every run from its
    // type's zero: false, 0, a space for a character and the empty text.
    // Risk: a run starting from a value nobody wrote, or a variable whose
    // type has an obvious zero refused.
    [Theory]
    [InlineData("Flag", null, false)]
    [InlineData("Count", null, 0)]
    [InlineData("Ratio", null, 0f)]
    [InlineData("Letter", null, ' ')]
    [InlineData("Note", 10, "")]
    public void AVariableWithoutAnInitialValue_StartsFromItsTypesZero(string type, int? maxLength, object zero)
    {
        ProgramParseResult result = Parse(Valid() with { Variables = [.. Valid().Variables!, new VariableConfig("Zero", type, maxLength)] });

        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        Assert.Equal(zero, result.Program.Variables[1].Initial);
    }

    // An input or an output whose parameter is not named is refused as a
    // missing value at its Parameter, whether the station's database reads
    // the parameters' types or not. Risk: a procedure called with a
    // parameter of no name, or of one the validator made up.
    [Theory]
    [InlineData(true, "Inputs")]
    [InlineData(true, "Outputs")]
    [InlineData(false, "Inputs")]
    [InlineData(false, "Outputs")]
    public void AParameterWithoutAName_IsRefused(bool typed, string list)
    {
        StepConfig execute = new(Execute: list == "Inputs"
            ? new ExecuteStepConfig("dbo.Controlla", [new ProcedureInputConfig(null, "whole", "OrderId")], [new ProcedureOutputConfig("Allowed", "flag", "Allowed")])
            : new ExecuteStepConfig("dbo.Controlla", [new ProcedureInputConfig("OrderId", "whole", "OrderId")], [new ProcedureOutputConfig(null, "flag", "Allowed")]));
        TransactionConfig config = WithStep(1, execute);

        ProgramParseResult result = typed ? Parse(config) : ParseUntyped(config);

        Assert.Contains(result.Errors, error => (error.Path, error.Code) == ($"$.Steps[1].Execute.{list}[0].Parameter", FieldCodes.ValueRequired));
    }

    // A set takes its value one way, from a datum or fixed: both and neither
    // are refused at the block with the code that says so. Risk: a value
    // picked from two the person wrote, or a block with none crashing the
    // validator.
    [Theory]
    [InlineData("Allowed", "true")]
    [InlineData(null, null)]
    public void ASet_FromADatumAndAFixedValue_OrNeither_IsRefused(string? from, string? value)
    {
        AssertRefusedWith(WithStep(2, new StepConfig(Set: new SetStepConfig("Esito", from, value))), "$.Steps[2].Set", ProgramCodes.SourceBothOrNeither);
    }

    // The valid program with one more tag in its first read.
    private static TransactionConfig WithArrayRead(ReadTagConfig tag)
    {
        ReadStepConfig read = Valid().Steps![0].Read!;
        return WithStep(0, new StepConfig(Read: read with { Tags = [.. read.Tags!, tag] }));
    }

    private static string Node(string member) => TestController.Address("Linea", member);

    private static ConditionConfig Trigger() => new(Compare: new CompareConfig(new TagConfig(Node("Trigger"), "Small"), ComparisonOperator.Equal, "1"));

    private static TransactionConfig WithStep(int index, StepConfig step)
    {
        List<StepConfig> steps = [.. Valid().Steps!];
        steps[index] = step;
        return Valid() with { Steps = steps };
    }

    private static StepConfig Execute(string from = "OrderId", string inputType = "whole", int? timeoutMs = 8000)
    {
        return new StepConfig(Execute: new ExecuteStepConfig(
            "dbo.Controlla",
            [new ProcedureInputConfig("OrderId", inputType, from), new ProcedureInputConfig("Mode", "whole", Value: "2")],
            [new ProcedureOutputConfig("Allowed", "flag", "Allowed")],
            timeoutMs));
    }

    private static TransactionConfig Valid()
    {
        return new TransactionConfig(
            "Workability",
            new ConditionConfig(All:
            [
                Trigger(),
                new ConditionConfig(Any:
                [
                    new ConditionConfig(Compare: new CompareConfig(new TagConfig(Node("Pronto"), "Flag"), ComparisonOperator.Equal, "true")),
                    new ConditionConfig(Not: new ConditionConfig(Compare: new CompareConfig(new TagConfig(Node("Manuale"), "Flag"), ComparisonOperator.Equal, "true")))
                ])
            ]),
            [new VariableConfig("Esito", "Flag")],
            [
                new StepConfig(Read: new ReadStepConfig("Dati pezzo",
                [
                    new ReadTagConfig("OrderId", Node("OrderId"), "Count"),
                    new ReadTagConfig("StationId", Node("StationId"), "Count")
                ])),
                Execute(),
                new StepConfig(Set: new SetStepConfig("Esito", From: "Allowed")),
                new StepConfig(Execute: new ExecuteStepConfig("dbo.Registra", [new ProcedureInputConfig("StationId", "whole", "StationId")], [])),
                new StepConfig(Write: new WriteStepConfig(null, [new WriteTagConfig(Node("Allowed"), "Flag", From: "Esito")]))
            ],
            new EndConfig(
                Done: new TagConfig(Node("Done"), "Flag"),
                Error: new TagConfig(Node("Error"), "Flag"),
                ErrorCode: new TagConfig(Node("ErrorCode"), "Count"),
                ErrorMessage: new TagConfig(Node("ErrorMessage"), "Note", 100),
                Reset: [new ResetConfig(Node("Trigger"), "Small", Value: "0")]));
    }
}
