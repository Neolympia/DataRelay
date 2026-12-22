using DataRelay.Contracts;
using DataRelay.Engine.Programs;
using DataRelay.Engine.Programs.Reading;
using Xunit;

namespace DataRelay.Testing;

// Programs for the runner's tests, built through the real parser so no test
// can hold a program the engine would refuse. The standard one reads a tag,
// hands it to a procedure, writes the result back and answers the PLC.
public static class TestProgram
{
    public static readonly string TriggerAddress = Address("Trigger");
    public static readonly string InputAddress = Address("In");
    public static readonly string OutputAddress = Address("Out");
    public static readonly string DoneAddress = Address("Done");
    public static readonly string ErrorAddress = Address("Error");
    public static readonly string ErrorCodeAddress = Address("ErrorCode");
    public static readonly string ErrorMessageAddress = Address("ErrorMessage");

    public static readonly PhaseTimeouts Timeouts = new(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));

    public static TransactionConfig Standard() => new(
        "Echo",
        new ConditionConfig(Compare: new CompareConfig(new TagConfig(TriggerAddress, "Small"), ComparisonOperator.Equal, "1")),
        [],
        [
            new StepConfig(Read: new ReadStepConfig("Ingressi", [new ReadTagConfig("In", InputAddress, "Count")])),
            new StepConfig(Execute: new ExecuteStepConfig("dbo.Echo", [new ProcedureInputConfig("In", "whole", "In")], [new ProcedureOutputConfig("Out", "whole", "Out")])),
            new StepConfig(Write: new WriteStepConfig(null, [new WriteTagConfig(OutputAddress, "Count", From: "Out")]))
        ],
        Answers(80) with { Reset = [new ResetConfig(TriggerAddress, "Small", Value: "0")] });

    // The four answers, the message in a String of the length given.
    public static EndConfig Answers(int messageLength) => new(
        Done: new TagConfig(DoneAddress, "Flag"),
        Error: new TagConfig(ErrorAddress, "Flag"),
        ErrorCode: new TagConfig(ErrorCodeAddress, "Count"),
        ErrorMessage: new TagConfig(ErrorMessageAddress, "Note", messageLength));

    public static TransactionProgram Parse(TransactionConfig config)
    {
        ProgramParseResult result = ProgramParser.Parse(config, new PlcRules(TestController.Instance, TestProtocol.MaxArrayLength, TestProtocol.Intervals), ParameterRules.Of(TestParameterTypes.Instance), Timeouts, "$");
        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        return result.Program;
    }

    public static string Address(string member) => TestController.Address("Line", member);
}
