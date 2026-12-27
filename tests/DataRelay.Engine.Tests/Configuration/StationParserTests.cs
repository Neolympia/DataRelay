using System.Text.Json;
using DataRelay.Contracts;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Programs;
using DataRelay.Engine.Programs.Reading;
using DataRelay.Engine.Validation;
using Xunit;

namespace DataRelay.Engine.Tests.Configuration;

// The station around its transactions: the link to the PLC, the credential,
// the default timeouts and the list of transactions itself. Each test starts
// from a station known good and breaks exactly one thing, on the test pieces.
// What a transaction may say is ProgramParserTests' business, what a section
// may say its piece's tests'.
public sealed class StationParserTests
{
    // A configuration that follows every rule is accepted without warnings,
    // and its literals are turned into the type of the tag they are compared
    // with, so nothing is converted during a live run.
    [Fact]
    public void Parse_ValidConfiguration_ProducesTypedPrograms()
    {
        StationParseResult result = StationParser.Parse(ValidConfig(), TestCatalog.Instance);

        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        TransactionProgram program = Assert.Single(result.Station.Transactions);
        Compare start = Assert.IsType<Compare>(program.Start);

        // The literal "5" was declared Int, so it arrives as a short rather
        // than as text waiting to be converted during a live run.
        Assert.Equal((short)5, start.Value);
        Assert.Empty(result.Warnings);
    }

    // The station's timeouts are what every block falls back to; a block may
    // name its own.
    [Fact]
    public void Parse_BlocksWithoutTimeouts_FallBackToTheStations_AndOneMayNameItsOwn()
    {
        StationConfig config = WithSteps(steps =>
        [
            steps[0],
            new StepConfig(Execute: steps[1].Execute! with { TimeoutMs = 30_000 }),
            steps[2]
        ]);

        StationParseResult result = StationParser.Parse(config, TestCatalog.Instance);

        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        IReadOnlyList<ProgramStep> blocks = Assert.Single(result.Station.Transactions).Steps;
        Assert.Equal(TimeSpan.FromMilliseconds(500), blocks[0].Timeout);
        Assert.Equal(TimeSpan.FromSeconds(30), blocks[1].Timeout);
    }

    // A problem found inside a transaction is reported with its path from the
    // station down, so the editor can point to the exact place in the file.
    [Fact]
    public void Parse_AProblemInATransaction_ComesWithItsPlaceInTheStation()
    {
        StationConfig config = ValidConfig() with { Transactions = [OnlyTransaction(ValidConfig()) with { Start = null }] };

        AssertRejected(config, "Transactions[0].Start");
    }

    // A transaction's warnings are passed on in the station's result with
    // their full path, and a warning alone does not make the station invalid;
    // otherwise the author would never see them.
    [Fact]
    public void Parse_AWarningInATransaction_ReachesTheStationsResult()
    {
        StationConfig config = ValidConfig() with { Transactions = [OnlyTransaction(ValidConfig()) with { End = null }] };

        StationParseResult result = StationParser.Parse(config, TestCatalog.Instance);

        Assert.True(result.Succeeded);
        Assert.Contains(result.Warnings, warning => warning.Path == "Transactions[0].End");
    }

    // A station without its default timeouts is refused with its own code at
    // the place they belong: every block would otherwise fall back to
    // nothing. Risk: a station applied with no timeouts, whose blocks never
    // expire or all expire at once.
    [Fact]
    public void Parse_WithoutTheDefaultTimeouts_IsRefusedWithItsCode()
    {
        StationParseResult result = StationParser.Parse(ValidConfig() with { Timeouts = null }, TestCatalog.Instance);

        Assert.False(result.Succeeded);
        Assert.Contains(result.Errors, error => (error.Path, error.Code) == ("Timeouts", StationCodes.StationTimeoutsMissing));
    }

    // Everything wrong comes back at once, even when the station's own
    // timeouts are among what is wrong.
    [Fact]
    public void Parse_StationTimeoutsWrong_StillListsTheTransactionsProblems()
    {
        StationConfig config = ValidConfig() with
        {
            Timeouts = new PhaseTimeoutsConfig(ReadMs: 0, ExecuteMs: 5_000, WriteMs: 500),
            Transactions = [OnlyTransaction(ValidConfig()) with { Start = null }]
        };

        StationParseResult result = StationParser.Parse(config, TestCatalog.Instance);

        Assert.Contains(result.Errors, error => error.Path == "Timeouts.ReadMs");
        Assert.Contains(result.Errors, error => error.Path == "Transactions[0].Start");
    }

    // A tag is written as the station's controller writes it, and one it does
    // not read as its own is refused where it stands. Risk: an address found
    // wrong only when the line runs.
    [Theory]
    [InlineData("Plc.BatchId")]
    [InlineData("\"BatchId\"")]
    [InlineData("BatchId")]
    public void Parse_AnAddressTheControllerDoesNotWrite_IsRejected(string address)
    {
        StationConfig config = WithSteps(steps =>
        [
            new StepConfig(Read: new ReadStepConfig(null, [new ReadTagConfig("BatchId", address, "Count")])),
            steps[1],
            steps[2]
        ]);

        AssertRejected(config, "Transactions[0].Steps[0].Read.Tags[0].Address");
    }

    // A station says which kind of controller it is, by the name of one in the
    // catalog, written in its case: one missing, empty, written in another
    // case or not in the catalog is refused. Risk: a station that passes
    // validation and then addresses its tags the wrong way on the PLC it was
    // meant for.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("test")]
    [InlineData("Siemens")]
    [InlineData("Boh")]
    public void Parse_AControllerNotInTheCatalog_IsRejected(string? controller)
    {
        AssertRejected(ValidConfig() with { Controller = controller }, "Controller");
    }

    // A station named "." or "..", or with a slash already written as an
    // address writes it, is refused at its name with its own code, and gives
    // no link either; a name that only holds dots among other characters, or a
    // slash as it is, is taken. Risk: a station that runs and that neither the
    // page nor the commands can take offline, since an address drops such a
    // segment or reads it as another name.
    [Theory]
    [InlineData(".", false)]
    [InlineData("..", false)]
    [InlineData("...", true)]
    [InlineData("Line.1", true)]
    [InlineData("Line 1/2", true)]
    [InlineData("Line 1%2f2", false)]
    public void Parse_AStationNamedAsAPathSegment_IsRefused(string name, bool taken)
    {
        StationConfig config = ValidConfig() with { Name = name };

        StationParseResult result = StationParser.Parse(config, TestCatalog.Instance);

        Assert.Equal(taken, result.Succeeded);
        Assert.Equal(taken, StationParser.ParsePlcLink(config, TestCatalog.Instance) is not null);
        Assert.Equal(taken ? [] : [("Name", StationCodes.StationNameIsDots)], result.Errors.Select(error => (error.Path, error.Code)));
    }

    // A station's name has at most 128 characters. Tried at the limit and one
    // past it. Risk: a station that runs and cannot be taken offline, since the
    // web server refuses an address as long as its name makes it.
    [Theory]
    [InlineData(128, true)]
    [InlineData(129, false)]
    public void Parse_AStationWithAVeryLongName_IsRefused(int length, bool taken)
    {
        StationParseResult result = StationParser.Parse(ValidConfig() with { Name = new string('n', length) }, TestCatalog.Instance);

        Assert.Equal(taken ? [] : [("Name", StationCodes.StationNameTooLong)], result.Errors.Select(error => (error.Path, error.Code)));
    }

    // A controller left out is refused once, as a value required; one the
    // catalog does not have is refused as unknown, with the name as written
    // among its values for the page's sentence. Risk: a missing controller
    // told twice, the second time as a controller named "", or a sentence on
    // the page without the name the person typed.
    [Theory]
    [InlineData(null, FieldCodes.ValueRequired, null)]
    [InlineData(" ", FieldCodes.ValueRequired, null)]
    [InlineData("Boh", StationCodes.StationControllerUnknown, "Boh")]
    public void Parse_AControllerMissingOrUnknown_IsToldOnceAtItsField(string? controller, string code, string? text)
    {
        StationParseResult result = StationParser.Parse(ValidConfig() with { Controller = controller }, TestCatalog.Instance);

        ConfigurationError refusal = Assert.Single(result.Errors, error => error.Path == "Controller");
        Assert.Equal(code, refusal.Code);
        Assert.Equal(text, refusal.Values?.GetValueOrDefault("text"));
    }

    // Only a known controller can read a station's tags, so with an unknown
    // one the station is refused for its controller alone and its
    // transactions report nothing; tried with a tag the test controller
    // would refuse.
    // Risk: tag errors that speak of a kind of PLC the station is not.
    [Fact]
    public void Parse_UnknownController_LeavesTheTransactionsUnread()
    {
        StationConfig valid = ValidConfig();
        StationConfig config = valid with
        {
            Controller = "Boh",
            Transactions = [OnlyTransaction(valid) with { Start = new ConditionConfig(Event: new EventConfig(new TagConfig("DB1.DBX0.0", "Flag"), EventKind.RisingEdge)) }],
        };

        StationParseResult result = StationParser.Parse(config, TestCatalog.Instance);

        ConfigurationError refusal = Assert.Single(result.Errors);
        Assert.Equal(StationCodes.StationControllerUnknown, refusal.Code);
    }

    // A station says how its PLC is reached in a "plc" part holding the
    // section of one protocol; without either, it is refused at "Plc" with
    // its own code. Risk: a station that cannot reach its PLC accepted, or
    // refused with a message about a field the file never had.
    [Fact]
    public void Parse_WithoutAProtocolToReachThePlc_IsRejectedAtPlc()
    {
        foreach (Dictionary<string, JsonElement>? plc in new Dictionary<string, JsonElement>?[] { null, [] })
        {
            StationParseResult result = StationParser.Parse(ValidConfig() with { Plc = plc }, TestCatalog.Instance);

            ConfigurationError refusal = Assert.Single(result.Errors);
            Assert.Equal(("Plc", StationCodes.StationPlcMissing), (refusal.Path, refusal.Code));
        }
    }

    // The length of an array is read against what one message of the
    // protocol the "plc" part names carries, even when that protocol's
    // section is wrong, and is unread when the part names no protocol the
    // catalog has, whose own error says why. Tried with an array one past
    // the test protocol's ceiling under a section without its host and
    // under a section of no protocol. Risk: an array the protocol cannot
    // carry hidden until the host is fixed, or a draft refused against a
    // ceiling no protocol of its set.
    [Fact]
    public void Parse_TheLengthOfAnArray_IsReadAgainstTheProtocolThePlcPartNames()
    {
        StationConfig array = WithSteps(steps =>
            [new StepConfig(Read: new ReadStepConfig(null, [new ReadTagConfig("Pesi", "Line/Pesi", "Count", Elements: TestProtocol.MaxArrayLength + 1)])), .. steps]);

        StationParseResult wrongSection = StationParser.Parse(array with { Plc = Plc(host: null) }, TestCatalog.Instance);
        StationParseResult noProtocol = StationParser.Parse(
            array with { Plc = new Dictionary<string, JsonElement> { ["elsewhere"] = StationConfigJson.Section(new TestPlcSection(Host)) } },
            TestCatalog.Instance);

        Assert.Contains(wrongSection.Errors, error => error.Code == ProgramCodes.ArrayElementsRange);
        Assert.Equal([StationCodes.StationPlcUnknown], noProtocol.Errors.Select(error => error.Code));
    }

    // A station says where its procedures run in a "database" part holding
    // the section of one provider; without either, it is refused at
    // "Database" with its own code, and a part that names its credential
    // gets no other refusal. Without the part, the credential it lacks is
    // told at once beside it. Risk: a station with nowhere to run its
    // procedures accepted, refused with a message about a field the file
    // never had, or a person fixing one missing thing only to be told of
    // the next.
    [Fact]
    public void Parse_WithoutAProviderToRunTheProcedures_IsRejectedAtDatabase()
    {
        foreach (DatabaseConfig database in new DatabaseConfig[] { new("Db"), new("Db") { Sections = [] } })
        {
            StationParseResult result = StationParser.Parse(ValidConfig() with { Database = database }, TestCatalog.Instance);

            ConfigurationError refusal = Assert.Single(result.Errors);
            Assert.Equal(("Database", StationCodes.StationDatabaseMissing), (refusal.Path, refusal.Code));
        }

        Assert.Equal(
            [("Database", StationCodes.StationDatabaseMissing), (DatabaseLink.CredentialPath, FieldCodes.ValueRequired)],
            StationParser.Parse(ValidConfig() with { Database = null }, TestCatalog.Instance).Errors.Select(error => (error.Path, error.Code)));
    }

    // A database part that names no provider leaves the procedures' types
    // unread, but the transactions are still checked for everything else:
    // their mistakes come with the database's own, and what an execute
    // block's output gives fits wherever it goes below, since its kind is not
    // known. Tried with an unknown section, a datum nobody gave a value and a
    // text output written to a DINT tag. Risk: a station drafted before its
    // database hiding its other mistakes until the database is written, or
    // listing errors that are not mistakes.
    [Fact]
    public void Parse_WithoutAProvider_StillChecksTheTransactions()
    {
        DatabaseConfig unknown = new("PlantDb") { Sections = new() { ["other"] = StationConfigJson.Section(new TestDatabaseSection()) } };
        var write = new StepConfig(Write: new WriteStepConfig(null,
        [
            new WriteTagConfig("Line/Ghost", "Small", From: "Ghost"),
            new WriteTagConfig("Line/Count", "Count", From: "Result")
        ]));
        StationConfig config = WithSteps(steps => [.. steps, write]) with { Database = unknown };

        StationParseResult result = StationParser.Parse(config, TestCatalog.Instance);

        Assert.False(result.Succeeded);
        Assert.Equal(
            [ProgramCodes.SourceNoValue, StationCodes.StationDatabaseUnknown],
            result.Errors.Select(error => error.Code).Order(StringComparer.Ordinal));
        Assert.Contains(result.Errors, error => error.Path == "Transactions[0].Steps[3].Write.Tags[0].From");
    }

    // A station runs its procedures on the connection its provider reads from
    // its section, as the provider gives it. Risk: the engine connecting with
    // another credential than the one the file names.
    [Fact]
    public void Parse_ADatabase_KeepsTheConnectionItsProviderReads()
    {
        Station station = StationParser.Parse(ValidConfig() with { Database = Database("Plant_Db2") }, TestCatalog.Instance).Station!;

        Assert.Equal(new DatabaseLink(TestCatalog.Provider, new TestDatabaseConnection(), "Plant_Db2"), station.Database);
    }

    // A protocol reaches only the controllers it says it speaks to: it takes
    // a station of one of them and refuses any other, at its own section, and
    // a link it refuses gives no connection. Risk: a station validated and
    // then sending its PLC addresses in a form that PLC cannot read.
    [Fact]
    public void PlcLink_ProtocolThatDoesNotSpeakToTheController_IsRejected()
    {
        var other = new TestController("Other");
        var catalog = new PieceCatalog([TestController.Instance, other], [new TestProtocol(TestCatalog.Section)], [new TestBridge(TestCatalog.Section, TestController.Instance.Name)], []);
        ErrorList errors = [];

        Assert.NotNull(PlcLinkParser.Parse(Plc(), TestController.Instance, catalog, errors));
        Assert.Empty(errors);
        Assert.Null(PlcLinkParser.Parse(Plc(), other, catalog, errors));
        ConfigurationError refusal = Assert.Single(errors);
        Assert.Equal(("Plc.Test", StationCodes.StationPlcUnsupported), (refusal.Path, refusal.Code));
    }

    // Each phase timeout must be positive, because a zero timeout would
    // expire at once and fail every run, and one that is not is refused at
    // its own field. Risk: every run failing, or the page pointing at the
    // wrong one of the three fields.
    [Theory]
    [InlineData(0, 5_000, 500, "Timeouts.ReadMs")]
    [InlineData(500, 0, 500, "Timeouts.ExecuteMs")]
    [InlineData(500, 5_000, 0, "Timeouts.WriteMs")]
    public void Parse_AZeroTimeout_IsRejectedAtItsField(int read, int execute, int write, string path)
    {
        StationConfig config = ValidConfig() with { Timeouts = new PhaseTimeoutsConfig(ReadMs: read, ExecuteMs: execute, WriteMs: write) };

        Assert.Equal(path, Assert.Single(StationParser.Parse(config, TestCatalog.Instance).Errors).Path);
    }

    // Two transactions of a station may not share a name, whatever the case:
    // the name identifies the transaction on the dashboard and when a station
    // is changed while running.
    [Fact]
    public void Parse_DuplicateTransactionNames_IsRejected()
    {
        TransactionConfig transaction = OnlyTransaction(ValidConfig());
        StationConfig config = ValidConfig() with { Transactions = [transaction, transaction with { Name = "startbatch" }] };

        AssertRejected(config, "Transactions");
    }

    // A station's start conditions watch at most the tags its protocol
    // watches, counted condition by condition, even where two conditions
    // watch the same tag; one more is refused at validation, with its own
    // code, rather than found out on the line. Tried with the test
    // protocol's 40 conditions of one tag and 20 of two, each passing, then
    // one condition more of each.
    [Fact]
    public void Parse_MoreWatchedTagsThanTheProtocolWatches_IsRejected()
    {
        TransactionConfig one = OnlyTransaction(ValidConfig());
        TransactionConfig two = one with
        {
            Start = new ConditionConfig(All:
            [
                one.Start!,
                new ConditionConfig(Compare: new CompareConfig(new TagConfig("Line/Other", "Small"), ComparisonOperator.Equal, "1"))
            ])
        };
        StationParseResult Parse(TransactionConfig transaction, int count) => StationParser.Parse(
            ValidConfig() with { Transactions = [.. Enumerable.Range(0, count).Select(i => transaction with { Name = $"T{i}" })] },
            TestCatalog.Instance);

        Assert.True(Parse(one, TestProtocol.MostWatched).Succeeded);
        Assert.True(Parse(two, TestProtocol.MostWatched / 2).Succeeded);
        foreach (StationParseResult beyond in new[] { Parse(one, TestProtocol.MostWatched + 1), Parse(two, (TestProtocol.MostWatched / 2) + 1) })
        {
            ConfigurationError error = Assert.Single(beyond.Errors);
            Assert.Equal(("Transactions", StationCodes.StationTooManyWatchedTags), (error.Path, error.Code));
        }
    }

    // A station runs from one to as many procedures at once as its protocol
    // watches tags: a transaction has one run in flight at most, so more
    // would never be used. Below one is refused whatever the protocol; with
    // no protocol known the upper bound is unread, as an array's length is.
    // Risk: a station that can never run, one refused against a ceiling no
    // protocol of its set, or one that asks for runs it can never make.
    // Tried with 1 and the test protocol's 40, passing, 0 and 41, refused
    // each with its code, then 0 and 41 under a "plc" part naming no
    // protocol.
    [Fact]
    public void Parse_ConcurrencyBeyondOneToTheWatchedTags_IsRejected()
    {
        StationParseResult Parse(int concurrency, Dictionary<string, JsonElement>? plc = null) =>
            StationParser.Parse(ValidConfig() with { MaxConcurrentExecutions = concurrency, Plc = plc ?? Plc() }, TestCatalog.Instance);
        Dictionary<string, JsonElement> unknown = new() { ["unknown"] = Plc()[TestCatalog.Section] };

        Assert.True(Parse(1).Succeeded);
        Assert.True(Parse(TestProtocol.MostWatched).Succeeded);
        ConfigurationError below = Assert.Single(Parse(0).Errors);
        Assert.Equal(("MaxConcurrentExecutions", StationCodes.StationConcurrencyBelowOne), (below.Path, below.Code));
        ConfigurationError above = Assert.Single(Parse(TestProtocol.MostWatched + 1).Errors);
        Assert.Equal(("MaxConcurrentExecutions", StationCodes.StationConcurrencyRange, TestProtocol.MostWatched), (above.Path, above.Code, (int)above.Values!["max"]));

        Assert.Contains(Parse(0, unknown).Errors, error => error.Code == StationCodes.StationConcurrencyBelowOne);
        Assert.DoesNotContain(Parse(TestProtocol.MostWatched + 1, unknown).Errors, error => error.Path == "MaxConcurrentExecutions");
    }

    // A credential's name holds only letters, digits and underscores, since it
    // names a file; tried with a hyphen, a space, an accented letter and a dot.
    // Anything else could leave the folder, or read as another name on another
    // file system.
    [Theory]
    [InlineData("Line-1")]
    [InlineData("Line 1")]
    [InlineData("Línea1")]
    [InlineData("plant.db")]
    public void Parse_CredentialNameBeyondLettersDigitsAndUnderscores_IsRejected(string name)
    {
        AssertRejected(ValidConfig() with { Database = Database(name) }, DatabaseLink.CredentialPath);
    }

    // A credential name may be 128 characters long: 128 passes and 129 does
    // not. A longer one could never be set on the page, whose file name has
    // that limit, so the station would ask for something nobody can give it.
    [Fact]
    public void Parse_CredentialNameBeyondItsLimit_IsRejected()
    {
        Assert.True(StationParser.Parse(ValidConfig() with { Database = Database(new string('A', 128)) }, TestCatalog.Instance).Succeeded);
        AssertRejected(ValidConfig() with { Database = Database(new string('A', 129)) }, DatabaseLink.CredentialPath);
    }

    // A credential name made of letters, digits and underscores is accepted.
    // Together with the refusal of other characters it keeps the check from
    // being stricter than the rule.
    [Fact]
    public void Parse_CredentialNameOfLettersDigitsAndUnderscores_IsAccepted()
    {
        Assert.True(StationParser.Parse(ValidConfig() with { Database = Database("Plant_Db2") }, TestCatalog.Instance).Succeeded);
    }

    // The link to the PLC is taken from the station's name, controller and
    // "plc" part alone, whatever its transactions hold: the editor browses the
    // PLC while they are still being written, so a half-written one must not
    // stop it.
    [Fact]
    public void ParsePlcLink_TransactionsMissingOrBroken_StillGivesTheLink()
    {
        StationConfig none = ValidConfig() with { Transactions = [] };
        StationConfig broken = ValidConfig() with { Transactions = [OnlyTransaction(ValidConfig()) with { Start = null }] };

        var expected = new PlcLink("Line1", TestController.Instance, TestCatalog.Protocol, new TestConnection(Machine: Host));
        Assert.False(StationParser.Parse(none, TestCatalog.Instance).Succeeded);
        Assert.Equal(expected, StationParser.ParsePlcLink(none, TestCatalog.Instance));
        Assert.Equal(expected, StationParser.ParsePlcLink(broken, TestCatalog.Instance));
    }

    // A link is given only when the name and the protocol's section pass the
    // same rules as in a whole station, so a session is never attempted on a
    // link the engine refuses.
    [Theory]
    [InlineData("  ", Host)]
    [InlineData("Line1", "")]
    [InlineData("Line1", null)]
    public void ParsePlcLink_NameOrSectionWrong_GivesNone(string name, string? host)
    {
        Assert.Null(StationParser.ParsePlcLink(ValidConfig() with { Name = name, Plc = Plc(host) }, TestCatalog.Instance));
    }

    // A link is given only with a controller the engine knows: the session
    // reads the PLC's tree and values as that controller lays them out, so a
    // link without one would browse a PLC as some other kind.
    [Theory]
    [InlineData(null)]
    [InlineData("Rockwell")]
    public void ParsePlcLink_ControllerMissingOrUnknown_GivesNone(string? controller)
    {
        Assert.Null(StationParser.ParsePlcLink(ValidConfig() with { Controller = controller }, TestCatalog.Instance));
    }

    // Every problem of a station is reported in one answer, not only the
    // first, so the author can fix the file in one pass.
    [Fact]
    public void Parse_SeveralProblems_ReportsAllOfThem()
    {
        StationConfig config = ValidConfig() with
        {
            Name = "   ",
            Database = Database(""),
            Plc = Plc(host: null)
        };

        StationParseResult result = StationParser.Parse(config, TestCatalog.Instance);

        Assert.False(result.Succeeded);
        Assert.Equal(3, result.Errors.Count);
    }

    private static void AssertRejected(StationConfig config, string expectedPath)
    {
        StationParseResult result = StationParser.Parse(config, TestCatalog.Instance);

        Assert.False(result.Succeeded);
        Assert.Contains(result.Errors, error => error.Path == expectedPath);
    }

    private static StationConfig WithSteps(Func<IReadOnlyList<StepConfig>, IReadOnlyList<StepConfig>> change)
    {
        StationConfig config = ValidConfig();
        return config with { Transactions = [OnlyTransaction(config) with { Steps = change(OnlyTransaction(config).Steps!) }] };
    }

    // The configurations here are built by the tests, so the transaction the
    // file might omit is always there.
    private static TransactionConfig OnlyTransaction(StationConfig config) => config.Transactions![0]!;

    private const string Host = "plc";

    private static DatabaseConfig Database(string? credential) => TestDatabaseSection.Part(credential);

    private static Dictionary<string, JsonElement> Plc(string? host = Host) =>
        new() { [TestCatalog.Section] = StationConfigJson.Section(new TestPlcSection(host)) };

    private static StationConfig ValidConfig()
    {
        return new StationConfig(
            "Line1",
            TestController.Instance.Name,
            Plc(),
            Database("PlantDb"),
            new PhaseTimeoutsConfig(ReadMs: 500, ExecuteMs: 5_000, WriteMs: 500),
            [
                new TransactionConfig(
                    "StartBatch",
                    new ConditionConfig(Compare: new CompareConfig(new TagConfig("Line/Trigger", "Small"), ComparisonOperator.Equal, "5")),
                    [],
                    [
                        new StepConfig(Read: new ReadStepConfig(null, [new ReadTagConfig("BatchId", "Line/BatchId", "Count")])),
                        new StepConfig(Execute: new ExecuteStepConfig(
                            "dbo.StartBatch",
                            [new ProcedureInputConfig("BatchId", "whole", "BatchId")],
                            [new ProcedureOutputConfig("Result", "text(80)", "Result")])),
                        new StepConfig(Write: new WriteStepConfig(null, [new WriteTagConfig("Line/Result", "Note", 80, From: "Result")]))
                    ],
                    new EndConfig(
                        Done: new TagConfig("Line/Done", "Flag"),
                        Error: new TagConfig("Line/Error", "Flag"),
                        ErrorCode: new TagConfig("Line/ErrorCode", "Count"),
                        ErrorMessage: new TagConfig("Line/ErrorMessage", "Note", 100)))
            ]);
    }
}
