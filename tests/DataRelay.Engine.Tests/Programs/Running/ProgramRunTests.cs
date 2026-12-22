using DataRelay.Contracts;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Programs;
using DataRelay.Engine.Programs.Running;
using Xunit;
using static DataRelay.Testing.TestProgram;

namespace DataRelay.Engine.Tests.Programs.Running;

// The values a run carries from one block to the next, and what it hands
// the PLC at the end.
public sealed class ProgramRunTests
{
    private static readonly float[] Two = [1f, 2f];
    private static readonly float[] Four = [1f, 2f, 3f, 4f];

    // An array lands in a datum with up to as many elements as the datum
    // holds, but goes into a tag only with exactly as many as the tag's index
    // range takes: a shorter one is kept (a later block may fill the rest),
    // yet never written to the PLC, whose tag would keep the old values
    // beyond it and mix them with the new. Tried with two floats read into a
    // datum of four and written to a tag of four, and four, which is
    // written. Risk: half an array written over a tag, the PLC taking the
    // rest of its elements for what the run decided.
    [Fact]
    public void AnArrayShorterThanTheTag_IsKept_ButNotWritten()
    {
        TransactionProgram program = Parse(Standard() with
        {
            Steps =
            [
                new StepConfig(Read: new ReadStepConfig(null, [new ReadTagConfig("Pesi", Address("Pesi"), "Ratio", Elements: 4)])),
                new StepConfig(Write: new WriteStepConfig(null, [new WriteTagConfig(Address("Copia"), "Ratio", From: "Pesi", Elements: 4)]))
            ]
        });
        WriteTag tag = Assert.Single(Assert.IsType<WriteStep>(program.Steps[1]).Tags);
        var run = new ProgramRun(new ProgramShape(program), program);

        run.Assign("Pesi", Two, "'Pesi'");

        TransactionException refused = Assert.Throws<TransactionException>(() => run.TagValue(tag, null));
        Assert.Equal(ErrorCode.ValueNotConvertible, refused.Error.Code);

        run.Assign("Pesi", Four, "'Pesi'");

        Assert.Equal(Four, run.TagValue(tag, null));
    }

    // A packet a procedure returned goes to a later procedure as the very
    // text it came back as, never rebuilt from what was taken out of it.
    // Risk: keys, numbers or spacing changed on the way between two
    // procedures that agree on them.
    [Fact]
    public void APacketAProcedureReturned_GoesOnAsItsVeryText()
    {
        TransactionProgram program = Parse(Standard() with
        {
            Steps =
            [
                new StepConfig(Execute: new ExecuteStepConfig("dbo.Dai", [], [new ProcedureOutputConfig("Pacco", "text", ToPacket: "P")])),
                new StepConfig(Execute: new ExecuteStepConfig("dbo.Prendi", [new ProcedureInputConfig("Pacco", "text", FromPacket: "P")], []))
            ]
        });
        const string Returned = """{ "B" : 1.50, "a": "x" }""";
        var run = new ProgramRun(new ProgramShape(program), program);

        run.Receive(Assert.Single(Assert.IsType<ExecuteStep>(program.Steps[0]).Outputs), Returned);

        Assert.Equal(Returned, run.ParameterValue(Assert.Single(Assert.IsType<ExecuteStep>(program.Steps[1]).Inputs)));
    }
}
