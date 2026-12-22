using System.Text.Json;
using DataRelay.Contracts;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Pieces;
using Xunit;

namespace DataRelay.WebStudio.Tests;

// One valid station of the test pieces (TestCatalog), built through the real
// parser so these tests can never hold a shape the engine would refuse.
public static class TestStation
{
    public const string Controller = TestCatalog.Name;

    public const string TransactionName = "Echo";

    public const string Credential = "Db";

    // The provider its database names, which a credential for it is set for.
    public const string Provider = TestDatabaseProvider.TestName;

    // The station with its database on a test provider whose signatures the
    // reader gives, the way the provider of a parsed station gives them.
    public static Station Asking(this Station station, IProcedureSignatureReader reader) =>
        station with { Database = station.Database with { Provider = new TestDatabaseProvider(Provider, signatures: reader) } };

    public const string Procedure = "dbo.Echo";

    public const string Host = "plc";

    // Where the "plc" part's section puts the PLC, as an error or a change
    // names it.
    public const string HostPath = "Plc.Test.Host";

    // A connection the test provider reads as well formed.
    public const string Connection = "server;db;login;password";

    // What the procedure declares, as the station's execute block names it.
    public static IReadOnlyList<ProcedureParameter> Signature => [Parameter("In", "whole", output: false)];

    // A parameter as the reader gives it: a type the provider cannot pass
    // has none.
    public static ProcedureParameter Parameter(string name, string type, bool output) =>
        new(name, type, TestParameterTypes.Read(type), output);

    public static Station Create()
    {
        StationParseResult result = StationParser.Parse(Config(), TestCatalog.Instance);
        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        return result.Station;
    }

    // A "plc" part reaching the PLC at the host given over the test protocol.
    public static Dictionary<string, JsonElement> Plc(string? host = Host) =>
        new() { [TestCatalog.Section] = StationConfigJson.Section(new TestPlcSection(host)) };

    // The station reaching its PLC at another host.
    public static StationConfig ReachedAt(this StationConfig config, string? host) => config with { Plc = Plc(host) };

    public static StationConfig UsingCredential(this StationConfig config, string? credential) => config with { Database = Database(credential) };

    public static DatabaseConfig Database(string? credential = Credential) => TestDatabaseSection.Part(credential);

    public static StationConfig Config(string name = "Linea1")
    {
        return new StationConfig(
            name,
            TestStation.Controller,
            Plc(),
            Database(),
            new PhaseTimeoutsConfig(ReadMs: 500, ExecuteMs: 5_000, WriteMs: 500),
            [
                new TransactionConfig(
                    TransactionName,
                    new ConditionConfig(Compare: new CompareConfig(new TagConfig("Plc/Trigger", "Small"), ComparisonOperator.Equal, "1")),
                    [],
                    [
                        new StepConfig(Read: new ReadStepConfig(null, [new ReadTagConfig("In", "Plc/In", "Count")])),
                        new StepConfig(Execute: new ExecuteStepConfig(Procedure, [new ProcedureInputConfig("In", "whole", "In")], []))
                    ],
                    new EndConfig(
                        Done: new TagConfig("Plc/Done", "Flag"),
                        Error: new TagConfig("Plc/Error", "Flag"),
                        ErrorCode: new TagConfig("Plc/ErrorCode", "Count"),
                        ErrorMessage: new TagConfig("Plc/ErrorMessage", "Note", 64),
                        Reset: [new ResetConfig("Plc/Trigger", "Small", Value: "0")]))
            ]);
    }
}
