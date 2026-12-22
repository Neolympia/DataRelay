using DataRelay.Contracts;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Programs;
using DataRelay.Engine.Tests.Runtime;
using Xunit;
using static DataRelay.Testing.TestProgram;

namespace DataRelay.Engine.Tests.Programs;

// Whether a transaction changed decides whether applying a station restarts
// it, so equality has to mean "says the same thing", whenever it was read.
// Records compare lists by reference, which would make every program read
// twice look changed; each list-holding part carries its own Equals.
public sealed class TransactionProgramEqualityTests
{
    // Two programs parsed from the same file are equal, so applying a station
    // whose transaction did not change leaves it running; if equality
    // compared lists by reference every reload would look like a change and
    // restart the transaction.
    [Fact]
    public void SameProgramReadTwice_IsEqual()
    {
        Assert.Equal(Parse(Combined()), Parse(Combined()));
    }

    public static TheoryData<string> Changes => new()
    {
        "name", "start", "variable", "read tag", "parameter type", "timeout", "write tag", "reset", "overclock", "overclock interval",
        "read name", "read timeout", "procedure", "write name", "write timeout", "done", "error", "error code", "error message",
    };

    // A difference in any one part of a program (name, start condition,
    // variables, blocks' names, tags read or written, procedures, parameter
    // types, timeouts, each answer, resets, overclock turned on or its
    // interval changed) makes the programs unequal; a part left out of
    // equality would let an edited transaction keep running its old program.
    [Theory]
    [MemberData(nameof(Changes))]
    public void AnyDifference_IsNotEqual(string change)
    {
        TransactionConfig config = change == "overclock interval" ? Combined() with { Overclock = 10 } : Combined();
        IReadOnlyList<StepConfig> steps = config.Steps!;
        ReadStepConfig read = steps[0].Read!;
        ExecuteStepConfig execute = steps[1].Execute!;
        WriteStepConfig write = steps[2].Write!;

        TransactionConfig changed = change switch
        {
            "name" => config with { Name = "Other" },
            "start" => config with { Start = Standard().Start },
            "variable" => config with { Variables = [new VariableConfig("Count", "Count", null, "1")] },
            "read tag" => config with { Steps = [new StepConfig(Read: read with { Tags = [read.Tags![0] with { As = "Renamed" }] }), With(steps[1], execute with { Inputs = [execute.Inputs![0] with { From = "Renamed" }] }), steps[2]] },
            "parameter type" => config with { Steps = [steps[0], With(steps[1], execute with { Inputs = [execute.Inputs![0] with { Type = "real" }] }), steps[2]] },
            "timeout" => config with { Steps = [steps[0], With(steps[1], execute with { TimeoutMs = 30_000 }), steps[2]] },
            "write tag" => config with { Steps = [steps[0], steps[1], new StepConfig(Write: write with { Tags = [write.Tags![0] with { Address = Address("Elsewhere") }] })] },
            "read name" => config with { Steps = [new StepConfig(Read: read with { Name = "Other" }), steps[1], steps[2]] },
            "read timeout" => config with { Steps = [new StepConfig(Read: read with { TimeoutMs = 30_000 }), steps[1], steps[2]] },
            "procedure" => config with { Steps = [steps[0], With(steps[1], execute with { ProcedureName = "dbo.Other" }), steps[2]] },
            "write name" => config with { Steps = [steps[0], steps[1], new StepConfig(Write: write with { Name = "Other" })] },
            "write timeout" => config with { Steps = [steps[0], steps[1], new StepConfig(Write: write with { TimeoutMs = 30_000 })] },
            "done" => config with { End = config.End! with { Done = new TagConfig(Address("Other"), "Flag") } },
            "error" => config with { End = config.End! with { Error = new TagConfig(Address("Other"), "Flag") } },
            "error code" => config with { End = config.End! with { ErrorCode = new TagConfig(Address("Other"), "Count") } },
            "error message" => config with { End = config.End! with { ErrorMessage = new TagConfig(Address("Other"), "Note", 80) } },
            "reset" => config with { End = config.End! with { Reset = [] } },
            "overclock" => config with { Overclock = 10 },
            "overclock interval" => config with { Overclock = 20 },
            _ => throw new ArgumentOutOfRangeException(nameof(change)),
        };

        Assert.NotEqual(Parse(config), Parse(changed));
    }

    // Two combinations of start conditions (all of, any of) are equal only
    // when they hold the same parts in the same order, and one with another
    // number of parts is not equal to either: a start condition edited in a
    // combination has to restart the transaction that watches it. Risk: a
    // combination compared by its kind alone, so that editing the tags it
    // lists is never noticed and the old condition keeps starting runs.
    [Fact]
    public void Combinations_AreEqualByTheirPartsInOrder()
    {
        Compare one = Assert.IsType<Compare>(Parse(Standard()).Start);
        Compare other = one with { Value = (short)2 };

        Assert.Equal(new AllOf([one, other]), new AllOf([one, other]));
        Assert.NotEqual(new AllOf([one, other]), new AllOf([other, one]));
        Assert.NotEqual(new AllOf([one]), new AllOf([one, other]));
        Assert.Equal(new AnyOf([one, other]), new AnyOf([one, other]));
        Assert.NotEqual(new AnyOf([one, other]), new AnyOf([other, one]));
        Assert.NotEqual(new AnyOf([one]), new AnyOf([one, other]));
    }

    // The outputs of a procedure block, the packet a write block takes its
    // values from and the number of blocks are part of what a program says,
    // as much as the rest: with any of them changed the program is another.
    // Risk: an edited block that keeps running as it was because what was
    // changed was left out of the comparison.
    [Fact]
    public void AProcedureOutput_AWritesPacket_AndTheNumberOfBlocks_AreComparedToo()
    {
        TransactionProgram program = Parse(Standard());
        ExecuteStep execute = Assert.IsType<ExecuteStep>(program.Steps[1]);
        WriteStep write = Assert.IsType<WriteStep>(program.Steps[2]);

        TransactionProgram noOutputs = program with { Steps = [program.Steps[0], execute with { Outputs = [] }, write] };
        TransactionProgram packet = program with { Steps = [program.Steps[0], execute, write with { FromPacket = "Other" }] };
        TransactionProgram shorter = program with { Steps = [program.Steps[0], execute] };

        Assert.NotEqual(program, noOutputs);
        Assert.NotEqual(program, packet);
        Assert.NotEqual(program, shorter);
    }

    // The settings of a station are compared apart from its transactions,
    // which are restarted one by one: different transactions must not read as
    // a changed station, while a different database, provider, concurrency
    // limit, protocol or kind of controller must, since the session reads
    // the PLC as its controller lays it out, over its protocol.
    [Fact]
    public void StationSettings_IgnoreTheTransactions()
    {
        Station one = TestTransaction.CreateStation("Line1", TestTransaction.Create("A"));
        Station other = TestTransaction.CreateStation("line1", TestTransaction.Create("B"));

        Assert.True(one.SharesStationSettingsWith(other));
        Assert.False(one.SharesStationSettingsWith(other with { Database = other.Database with { Credential = "Elsewhere" } }));
        Assert.False(one.SharesStationSettingsWith(other with { Database = other.Database with { Provider = new TestDatabaseProvider(TestDatabaseProvider.TestName) } }));
        Assert.False(one.SharesStationSettingsWith(other with { Plc = other.Plc with { Protocol = new TestProtocol(TestCatalog.Section) } }));
        Assert.False(one.SharesStationSettingsWith(other with { MaxConcurrentExecutions = 1 }));
        Assert.False(one.SharesStationSettingsWith(other with { Plc = other.Plc with { Controller = new TestController("Other") } }));
    }

    // The standard program with a start that holds lists of its own, the part
    // most easily compared by reference by mistake.
    private static TransactionConfig Combined()
    {
        return Standard() with
        {
            Start = new ConditionConfig(All:
            [
                Standard().Start!,
                new ConditionConfig(Not: new ConditionConfig(Compare: new CompareConfig(new TagConfig(Address("Busy"), "Flag"), ComparisonOperator.Equal, "true")))
            ])
        };
    }

    private static StepConfig With(StepConfig step, ExecuteStepConfig execute) => step with { Execute = execute };
}
