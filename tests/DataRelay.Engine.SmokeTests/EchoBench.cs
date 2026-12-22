using System.Text.Json;
using DataRelay.Contracts;
using DataRelay.Controllers.Siemens;
using DataRelay.Databases.SqlServer;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Hosting;
using DataRelay.Engine.Observability;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using DataRelay.Protocols.OpcUa;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DataRelay.Engine.SmokeTests;

// The bench's "Echo" station installed and run as every host does it: the
// station and its credential sealed in folders of their own, the engine
// prepared from them with the pieces compiled in and registered in a host
// with AddEngine. Its one transaction reads Input and Label, hands them to a
// procedure that doubles the one and upper-cases the other, writes both back
// and answers. A second session, straight to the PLC, plays the PLC program.
internal sealed class EchoBench(S7PlcFixture plc, SqlServerFixture sql) : IDisposable
{
    public static readonly PlcTag Trigger = BenchTags.Tag(BenchTags.EchoTrigger, SiemensTypes.Int);
    public static readonly PlcTag Input = BenchTags.Tag(BenchTags.EchoInput, SiemensTypes.DInt);
    public static readonly PlcTag Label = BenchTags.Tag(BenchTags.EchoLabel, SiemensTypes.String, 64);
    public static readonly PlcTag Doubled = BenchTags.Tag(BenchTags.EchoDoubled, SiemensTypes.DInt);
    public static readonly PlcTag LabelUpper = BenchTags.Tag(BenchTags.EchoLabelUpper, SiemensTypes.String, 64);
    public static readonly PlcTag Done = BenchTags.Tag(BenchTags.EchoDone, SiemensTypes.Bool);
    public static readonly PlcTag Error = BenchTags.Tag(BenchTags.EchoError, SiemensTypes.Bool);
    public static readonly PlcTag Code = BenchTags.Tag(BenchTags.EchoErrorCode, SiemensTypes.DInt);
    public static readonly PlcTag Message = BenchTags.Tag(BenchTags.EchoErrorMessage, SiemensTypes.String, 64);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "DataRelayEchoBench", Guid.NewGuid().ToString("N"));

    // The station reaching its PLC at endpointUrl, which a test may put a
    // faulty link in front of, and calling procedure.
    public Task<Running> StartAsync(string endpointUrl, string procedure, PhaseTimeoutsConfig timeouts, CancellationToken ct) =>
        StartAsync(endpointUrl, procedure, timeouts, 0, ct);

    // The same with idle more transactions, copies of the echo started by
    // the batch's trigger, which the echo tests never raise: a station with
    // many start conditions on its subscription.
    public async Task<Running> StartAsync(string endpointUrl, string procedure, PhaseTimeoutsConfig timeouts, int idle, CancellationToken ct)
    {
        EngineStartup startup = await PrepareAsync(Config(endpointUrl, procedure, timeouts, idle), ct);
        Assert.Empty(startup.Problems);
        Station station = Assert.Single(startup.Stations);

        HostApplicationBuilder builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Services.AddLogging();
        builder.Services.AddEngine(startup);
        IHost host = builder.Build();
        await host.StartAsync(ct);
        return new Running(host, station);
    }

    // What the PLC program does to ask for a run: it fills the inputs,
    // clears the previous answer and raises the trigger.
    public static async Task RequestAsync(IPlcSession probe, int input, string label, CancellationToken ct)
    {
        await probe.WriteAsync([new(Input, input), new(Label, label), new(Done, false), new(Error, false)], ct);
        await probe.WriteAsync([new(Trigger, (short)1)], ct);
    }

    // Done or Error raised within the wait, read as the PLC program reads them.
    public static async Task WaitForAnswerAsync(IPlcSession probe, TimeSpan within, CancellationToken ct)
    {
        DateTime deadline = DateTime.UtcNow + within;
        while (DateTime.UtcNow < deadline)
        {
            IReadOnlyList<object?> flags = await probe.ReadAsync([Done, Error], ct);
            if (flags[0] is true || flags[1] is true)
            {
                return;
            }

            await Task.Delay(50, ct);
        }

        Assert.Fail("The engine never answered the PLC.");
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    // What an installation holds before its first start: the station file
    // and the credential sealed under one data key, and the PLC's certificate
    // in OPC UA's trusted store, where an operator puts it.
    private async Task<EngineStartup> PrepareAsync(StationConfig config, CancellationToken ct)
    {
        string stations = Path.Combine(_root, "stations");
        string secrets = Path.Combine(_root, "secrets");
        string protocols = Path.Combine(_root, "protocols");

        DataSeal seal = EnginePreparation.SealOf(stations, secrets, new PlainKeyKeeper());
        SealedStations.Write(stations, secrets, "echo", StationConfigJson.Serialize(config));
        new SealedSecrets(secrets, seal).Save("Db", new Credential(SqlServerLinkConfig.Section, new Secret(sql.ConnectionString)));

        string trusted = Path.Combine(ProtocolFolders.Of(EngineSetup.Catalog.Protocols[0], protocols), "trusted", "certs");
        Directory.CreateDirectory(trusted);
        await File.WriteAllBytesAsync(Path.Combine(trusted, "plc.der"), plc.Certificate.RawData, ct);

        return await EnginePreparation.PrepareAsync(stations, NullLoggerFactory.Instance, protocols, secrets, seal, EngineSetup.Catalog, ct);
    }

    private static StationConfig Config(string endpointUrl, string procedure, PhaseTimeoutsConfig timeouts, int idle)
    {
        var config = new StationConfig(
            "Echo",
            SiemensController.Instance.Name,
            new Dictionary<string, JsonElement> { [OpcUaLinkConfig.Section] = StationConfigJson.Section(new OpcUaLinkConfig(endpointUrl, OpcUaSecurityPolicy.Basic256Sha256)) },
            new DatabaseConfig("Db") { Sections = new() { [SqlServerLinkConfig.Section] = StationConfigJson.Section(new SqlServerLinkConfig()) } },
            timeouts,
            [
                new TransactionConfig(
                    "Echo",
                    new ConditionConfig(Compare: new CompareConfig(new TagConfig(BenchTags.EchoTrigger, "Int"), ComparisonOperator.Equal, "1")),
                    [],
                    [
                        new StepConfig(Read: new ReadStepConfig(null,
                        [
                            new ReadTagConfig("Input", BenchTags.EchoInput, "DInt"),
                            new ReadTagConfig("Label", BenchTags.EchoLabel, "String", 64)
                        ])),
                        new StepConfig(Execute: new ExecuteStepConfig(
                            procedure,
                            [new ProcedureInputConfig("Input", "int", "Input"), new ProcedureInputConfig("Label", "nvarchar(64)", "Label")],
                            [new ProcedureOutputConfig("Doubled", "int", "Doubled"), new ProcedureOutputConfig("LabelUpper", "nvarchar(64)", "LabelUpper")])),
                        new StepConfig(Write: new WriteStepConfig(null,
                        [
                            new WriteTagConfig(BenchTags.EchoDoubled, "DInt", From: "Doubled"),
                            new WriteTagConfig(BenchTags.EchoLabelUpper, "String", 64, From: "LabelUpper")
                        ]))
                    ],
                    new EndConfig(
                        Done: new TagConfig(BenchTags.EchoDone, "Bool"),
                        Error: new TagConfig(BenchTags.EchoError, "Bool"),
                        ErrorCode: new TagConfig(BenchTags.EchoErrorCode, "DInt"),
                        ErrorMessage: new TagConfig(BenchTags.EchoErrorMessage, "String", 64),
                        Reset: [new ResetConfig(BenchTags.EchoTrigger, "Int", Value: "0")]))
            ]);

        TransactionConfig echo = config.Transactions![0]!;
        var idleStart = new ConditionConfig(Compare: new CompareConfig(new TagConfig(BenchTags.BatchTrigger, "Int"), ComparisonOperator.Equal, "1"));
        config = config with
        {
            Transactions = [echo, .. Enumerable.Range(1, idle).Select(at => echo with { Name = $"Idle{at}", Start = idleStart })]
        };

        // A station the parser refuses is a broken test, told with its errors.
        ValidStation.From(config);
        return config;
    }

    // The service started, with the station it serves; disposing it stops it.
    public sealed class Running(IHost host, Station station) : IAsyncDisposable
    {
        public Station Station => station;

        public StationSnapshot Snapshot() => host.Services.GetRequiredService<EngineState>().Snapshot().Stations[0];

        public async ValueTask DisposeAsync()
        {
            await host.StopAsync(CancellationToken.None);
            host.Dispose();
        }
    }
}
