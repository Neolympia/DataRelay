using DataRelay.Contracts;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Programs;

namespace DataRelay.Engine.Tests.Runtime;

// Builds a validated transaction through the real parser, so the station
// tests exercise the same objects the engine will see and can never hold a
// shape the validator would refuse: a start on Trigger = 1, a read of In, a
// procedure, a write of Out, and the four answers.
public static class TestTransaction
{
    public static TransactionProgram Create(string name = "T", bool withOutput = true, string triggerAddress = "Line/Trigger", int? executeTimeoutMs = null)
    {
        List<StepConfig> steps =
        [
            new(Read: new ReadStepConfig(null, [new ReadTagConfig("In", TestProgram.InputAddress, "Count")])),
            new(Execute: new ExecuteStepConfig(
                "dbo.Test",
                [new ProcedureInputConfig("In", "whole", "In")],
                withOutput ? [new ProcedureOutputConfig("Out", "whole", "Out")] : [],
                executeTimeoutMs))
        ];
        if (withOutput)
        {
            steps.Add(new StepConfig(Write: new WriteStepConfig(null, [new WriteTagConfig(TestProgram.OutputAddress, "Count", From: "Out")])));
        }

        var config = new TransactionConfig(
            name,
            new ConditionConfig(Compare: new CompareConfig(new TagConfig(triggerAddress, "Small"), ComparisonOperator.Equal, "1")),
            [],
            steps,
            TestProgram.Answers(64));

        return TestProgram.Parse(config);
    }

    public static Station CreateStation(params TransactionProgram[] transactions) => CreateStation("Test", transactions);

    public static Station CreateStation(string name, params TransactionProgram[] transactions)
    {
        return new Station(
            new PlcLink(name, TestController.Instance, TestCatalog.Protocol, new TestConnection()),
            new DatabaseLink(TestCatalog.Provider, new TestDatabaseConnection(), "Db"),
            TestProgram.Timeouts,
            transactions,
            MaxConcurrentExecutions: 4);
    }
}
