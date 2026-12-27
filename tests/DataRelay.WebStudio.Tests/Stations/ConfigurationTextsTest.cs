using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DataRelay.Contracts;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Dispatch;
using DataRelay.Engine.Hosting;
using DataRelay.Engine.Logs;
using DataRelay.Engine.Observability;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Runtime;
using DataRelay.Engine.Secrets;
using DataRelay.Engine.Validation;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Stations;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DataRelay.WebStudio.Tests.Stations;

// Every configuration error is produced here by the code that makes it, from
// invalid stations and from the studio's editor and signature check, and then
// held to the page's English text. The invalid files are read with the pieces
// compiled in, whose codes reach the page; the editor and the signature check
// work on the test pieces, whose own codes no server sends.
public sealed partial class ConfigurationTextsTest
{
    private static readonly AuditActor By = new("mario", AuditActor.Session, "10.0.0.7");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // For every configuration error the server produces, the English text of
    // the page for its code, with its gaps filled from its values the way the
    // page fills them, is the very sentence of its message. The messages are
    // what a log and a caller of the API read, the texts are what the
    // person at the page reads, and they are written twice.
    // Risk: the two drift apart, and the reader of the page is told something
    // other than what the server decided, or a gap is left unfilled.
    [Fact]
    public async Task ThePageSaysWhatTheServerSays_ForEveryErrorTheServerProduces()
    {
        Dictionary<string, string> texts = PageTexts();
        List<ConfigurationError> errors = [.. (await ProduceAsync()).Where(error => !TestPieceCodes.Contains(error.Code))];

        string[] differences = [.. errors
            .Select(error => (error.Code, Page: texts.TryGetValue(error.Code, out string? text) ? Fill(text, error.Values, texts) : "(no text)", error.Message, error.Path))
            .Where(found => found.Page != found.Message)
            .Select(found => $"{found.Code}: page \"{found.Page}\" vs server \"{found.Message}\" at {found.Path}")
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];

        Assert.True(errors.Count > 0);
        Assert.True(differences.Length == 0, string.Join(Environment.NewLine, differences));
    }

    // Every refusal the stations' routes answer when a PLC cannot be browsed,
    // a length found or a signature read, and the one for a controller
    // DataRelay does not have, has a text on the page, and the page fills
    // each gap of it from the values the refusal carries, leaving none as
    // written and using every value. Tried with every status but the
    // successes, each given distinctive details. Risk: a person told
    // "{detail}" or "{provider}" where the cause should be, because a value
    // was not sent along with the code.
    [Fact]
    public void EveryRefusalOfTheStationsRoutes_FillsItsPageTextFromItsValues()
    {
        Dictionary<string, string> texts = PageTexts();
        List<Refusal> refusals =
        [
            .. Enum.GetValues<BrowseStatus>().Where(status => status != BrowseStatus.Found)
                .Select(status => StationAnswers.Children(new BrowseAnswer(status, Detail: "the-detail")).Refusal!),
            .. Enum.GetValues<SignatureStatus>().Where(status => status != SignatureStatus.Found)
                .Select(status => StationAnswers.Signature(SignatureAnswer.Of(status, "the-detail", "the-provider"), " dbo.the-procedure ").Refusal!),
            TransactionSchemas.Unknown("the-controller").Refusal!
        ];

        string[] faults = [.. refusals.SelectMany<Refusal, string>(refusal =>
        {
            if (!texts.TryGetValue(refusal.Code, out string? text))
            {
                return [$"{refusal.Code}: no text on the page"];
            }

            string filled = Fill(text, refusal.Values, texts);
            return Gap().Matches(filled).Select(gap => $"{refusal.Code}: {gap.Value} left unfilled")
                .Concat((refusal.Values ?? new Dictionary<string, object>()).Where(pair => !filled.Contains((string)pair.Value, StringComparison.Ordinal))
                    .Select(pair => $"{refusal.Code}: the value of {pair.Key} is not shown"));
        })];

        Assert.True(refusals.Count > 15);
        Assert.True(faults.Length == 0, string.Join(Environment.NewLine, faults));
    }

    // Every controller, protocol, provider and probe compiled in has a text
    // on the page for its label, and that text is its title, which the
    // server and the terminal write where the page shows the label; every
    // field of a protocol's section and of what a probe asks for a search
    // has a text for its label and its hint, and every provider's
    // parameters' type and every probe's obstacle a text for its label. Risk: a piece, a field or a
    // type shown by its bare key, or a piece named one way on the page and
    // another in the logs and at the terminal.
    [Fact]
    public void EveryPieceLabel_HasThePageTextOfItsTitle()
    {
        Dictionary<string, string> texts = PageTexts();
        IPiece[] pieces = [.. EngineSetup.Catalog.Pieces];
        string[] fieldTexts =
        [
            .. EngineSetup.Catalog.Protocols
                .SelectMany(protocol => protocol.Fields.Prepend(protocol.Address))
                .Concat(EngineSetup.Catalog.Probes.SelectMany(probe => probe.Fields))
                .SelectMany(field => field.Hint is null ? [field.Label] : new[] { field.Label, field.Hint }),
            .. EngineSetup.Catalog.Providers.Select(provider => provider.Types.Label),
            .. EngineSetup.Catalog.Probes.SelectMany(probe => probe.Obstacles).Select(obstacle => obstacle.Label)
        ];

        Assert.NotEmpty(pieces);
        Assert.All(pieces, piece => Assert.Equal(piece.Title, texts.GetValueOrDefault(piece.Label)));
        Assert.All(fieldTexts, key => Assert.Contains(key, texts.Keys));
    }

    // Every code the server can send, the engine's and the studio's, is
    // produced by the invalid inputs this class sends (station files, edits,
    // signatures), so that no code escapes the comparison of its text; a code
    // that no input produces is named. Risk: a new code added with a text that
    // differs from its message, and never compared because no input reaches it.
    [Fact]
    public async Task EveryCodeIsProducedByTheInvalidInputs()
    {
        IReadOnlyList<string> all = ServerCodes.All();
        HashSet<string> produced = [.. (await ProduceAsync()).Select(error => error.Code)];

        string[] missing = [.. all.Where(code => !produced.Contains(code)).Order(StringComparer.Ordinal)];

        Assert.NotEmpty(all);
        Assert.True(missing.Length == 0, "No input produces: " + string.Join(", ", missing));
    }

    private static async Task<List<ConfigurationError>> ProduceAsync()
    {
        List<ConfigurationError> errors = [];

        foreach (string document in InvalidStations.Documents())
        {
            errors.AddRange(Everything(StationFile.Parse(document, EngineSetup.Catalog)));
        }

        foreach (StationConfig config in InvalidStations.Objects())
        {
            errors.AddRange(Everything(StationParser.Parse(config, TestCatalog.Instance)));
        }

        errors.AddRange(await FilesAsync());
        errors.AddRange(await EditsAsync());
        errors.AddRange(await SignaturesAsync());

        // From a resolver that says so: reaching them through a kept file
        // needs DPAPI, and their texts must be compared wherever the tests run.
        DatabaseLink database = new(TestCatalog.Provider, new TestDatabaseConnection(), "PlantDb");
        foreach (SealedState state in (SealedState[])[SealedState.Unreadable, SealedState.Absent])
        {
            Assert.False(DatabaseCredential.TryConnectionOf(database, new NothingResolved(state), TestCatalog.Instance, out _, out ConfigurationError? problem));
            errors.Add(problem);
        }

        // An Overclock on a protocol that reads no tag at an interval of its
        // own, which no protocol compiled in is.
        var noOverclock = new PieceCatalog(
            TestCatalog.Instance.Controllers,
            [new TestProtocol(TestCatalog.Section, overclockIntervals: [])],
            TestCatalog.Instance.Bridges,
            TestCatalog.Instance.Providers);
        StationConfig overclocked = TestStation.Config() with { Transactions = [TestStation.Config().Transactions![0]! with { Overclock = 10 }] };
        errors.AddRange(Everything(StationParser.Parse(overclocked, noOverclock)));

        // A controller the station's protocol does not speak to, which no
        // station of the catalog's controllers can reach.
        ErrorList unreachable = [];
        PlcLinkParser.Parse(TestStation.Plc(), new TestController("Other"), TestCatalog.Instance, unreachable);
        errors.AddRange(unreachable);

        // More problems than a station lists.
        errors.AddRange(Everything(StationParser.Parse(TestStation.Config() with { Transactions = new TransactionConfig?[ErrorList.Most + 1]! }, TestCatalog.Instance)));

        // Why a probe cannot search, which is no error of a file but is told
        // by a code and its sentence too, whatever the tests run on.
        errors.AddRange(EngineSetup.Catalog.Probes
            .SelectMany(probe => probe.Obstacles)
            .Select(obstacle => new ConfigurationError("", obstacle.Code, obstacle.Reason)));
        return errors;
    }

    // The codes the test pieces' own errors carry.
    private static readonly HashSet<string> TestPieceCodes = [.. TestCatalog.Instance.Pieces.SelectMany(piece => piece.Codes)];

    private static IEnumerable<ConfigurationError> Everything(StationParseResult result) => [.. result.Errors, .. result.Warnings];

    // The failures of reading files and of gathering them into a set.
    private static async Task<List<ConfigurationError>> FilesAsync()
    {
        string directory = Directory.CreateTempSubdirectory("datarelay-texts-").FullName;
        try
        {
            string keys = Path.Combine(directory, "keys");
            DataSeal SealOf(string folder) => new(keys, new PlainKeyKeeper(), folder);
            void Seal(string folder, string id, string json) =>
                StationFile.OnlineSealedIn(folder, SealOf(folder)).Write(id, Encoding.UTF8.GetBytes(json));

            string missing = Path.Combine(directory, "missing");
            List<ConfigurationError> errors = [StationSet.Load(missing, SealOf(missing), TestCatalog.Instance).Errors.Single().Error];

            string clashes = Directory.CreateDirectory(Path.Combine(directory, "clashes")).FullName;
            Seal(clashes, "a", StationConfigJson.Serialize(TestStation.Config()));
            Seal(clashes, "b", StationConfigJson.Serialize(TestStation.Config()));
            await File.WriteAllTextAsync(Path.Combine(clashes, "c.json"), "{}", Ct);
            errors.AddRange(StationSet.Load(clashes, SealOf(clashes), TestCatalog.Instance).Errors.Select(error => error.Error));

            string crowd = Directory.CreateDirectory(Path.Combine(directory, "crowd")).FullName;
            foreach (int i in Enumerable.Range(0, StationSet.MaxStations + 1))
            {
                Seal(crowd, i.ToString(CultureInfo.InvariantCulture), "{}");
            }

            errors.AddRange(StationSet.Load(crowd, SealOf(crowd), TestCatalog.Instance).Errors.Select(error => error.Error));
            return errors;
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    // What the studio's editor refuses or warns of, with the real supervisor
    // behind it and PLCs that never answer.
    private static async Task<List<ConfigurationError>> EditsAsync()
    {
        string directory = Directory.CreateTempSubdirectory("datarelay-texts-").FullName;
        var supervisor = new StationSupervisor(new UnreachablePlc(), new NoDatabase(), new EngineState([]), NullLoggerFactory.Instance, new StationWaits { Backoff = TimeSpan.FromSeconds(10) });
        var audit = new AuditLog(Path.Combine(directory, "audit"), TestSeal.In(directory), TimeProvider.System);
        try
        {
            StationEditor Editor(StationFolder folder, ISecretResolver secrets)
            {
                var online = new OnlineStations(new Dictionary<string, StationSource>());
                return new StationEditor(
                    folder,
                    TestStationFolder.OnlineIn(directory),
                    TestStationFolder.VersionsIn(directory),
                    online,
                    TestStationFolder.FourEyesIn(directory),
                    TestStationFolder.ApprovalsIn(directory, online),
                    supervisor,
                    secrets,
                    new SignatureCheck(),
                    audit,
                    TestCatalog.With(signatures: new StandInReader(new SignatureFound(TestStation.Signature)), fields: [new SectionField("policy", "label", null, ["Strong"], "None")]),
                    new LogAliases());
            }

            using StationEditor editor = Editor(TestStationFolder.In(directory), new OneSecret(TestStation.Credential));
            List<ConfigurationError> errors = [];

            async Task Save(string id, StationConfig config)
            {
                using JsonDocument body = JsonDocument.Parse(StationConfigJson.Serialize(config));
                errors.AddRange((await editor.SaveAsync(id, body.RootElement, null, By, Ct)).Errors);
            }

            errors.AddRange((await editor.CreateAsync(" ", null, TestStation.Controller, null, By, Ct)).Errors);
            await editor.CreateAsync("Linea0", TestStation.Host, TestStation.Controller, null, By, Ct);
            errors.AddRange((await editor.CreateAsync("linea0", null, TestStation.Controller, null, By, Ct)).Errors);
            errors.AddRange((await editor.CreateAsync("Linea8", null, TestStation.Controller, new Dictionary<string, string?> { ["nope"] = "x" }, By, Ct)).Errors);
            errors.AddRange((await editor.CreateAsync("Linea8", null, TestStation.Controller, new Dictionary<string, string?> { ["policy"] = "Weak" }, By, Ct)).Errors);

            foreach (string text in new[] { "null", """{"nope":1}""" })
            {
                using JsonDocument body = JsonDocument.Parse(text);
                errors.AddRange((await editor.SaveAsync("odd", body.RootElement, null, By, Ct)).Errors);
            }

            using (JsonDocument empty = JsonDocument.Parse("{}"))
            {
                errors.AddRange((await editor.SaveAsync("../out", empty.RootElement, null, By, Ct)).Errors);
                errors.AddRange((await editor.SaveAsync("linea0", empty.RootElement, "of another file", By, Ct)).Errors);
            }

            await Save("large", TestStation.Config() with { Name = new string('n', StationEditor.MaxStationBytes) });
            string full = Directory.CreateDirectory(Path.Combine(directory, "full")).FullName;
            StationFolder crowd = TestStationFolder.In(full);
            foreach (int i in Enumerable.Range(0, StationSet.MaxStations))
            {
                await crowd.WriteAsync($"s{i}", "{}", Ct);
            }

            using (StationEditor crowded = Editor(crowd, new OneSecret(TestStation.Credential)))
            {
                errors.AddRange((await crowded.CreateAsync("Linea9", null, TestStation.Controller, null, By, Ct)).Errors);
            }

            errors.AddRange((await editor.DeleteAsync("nowhere", By, "Cleaning", Ct)).Errors);
            errors.AddRange((await editor.DeleteAsync("nowhere", By, null, Ct)).Errors);
            errors.AddRange((await editor.TakeOfflineAsync("Nobody", By, "Cleaning", Ct)).Errors);

            // A station running under a name that another file now claims.
            await Save("running", TestStation.Config());
            Assert.Equal(EditStatus.Done, (await editor.ApplySavedAsync(directory, "running", By, "Commissioning", Ct)).Status);
            errors.AddRange((await editor.ApplyVersionAsync("running", 2, By, "Going back", Ct)).Errors);
            await Save("running", TestStation.Config("Renamed"));
            await Save("claiming", TestStation.Config());
            errors.AddRange((await editor.ApplySavedAsync(directory, "claiming", By, "Commissioning", Ct)).Errors);

            // A credential nobody set, as the studio's resolver and as a plain one describe it.
            await Save("nocredential", TestStation.Config("Third").UsingCredential("Nowhere"));
            errors.AddRange((await editor.ApplySavedAsync(directory, "nocredential", By, "Commissioning", Ct)).Errors);
            using (StationEditor plain = Editor(TestStationFolder.In(directory), new NoSecrets()))
            {
                errors.AddRange((await plain.ApplySavedAsync(directory, "nocredential", By, "Commissioning", Ct)).Errors);
            }

            // A credential set for another provider than the station's.
            using (StationEditor otherProvider = Editor(TestStationFolder.In(directory), new OneSecret("Nowhere", "Other")))
            {
                errors.AddRange((await otherProvider.ApplySavedAsync(directory, "nocredential", By, "Commissioning", Ct)).Errors);
            }

            await Save("spelt1", TestStation.Config("Fourth").UsingCredential("PlantDb"));
            await Save("spelt2", TestStation.Config("Fifth").UsingCredential("PLANTDB"));
            var none = new OnlineStations(new Dictionary<string, StationSource>());
            var overview = new StationOverview(TestStationFolder.In(directory), none, TestStationFolder.ApprovalsIn(directory, none), TestCatalog.With());
            errors.AddRange((await overview.GetAsync("spelt1", Ct))!.Warnings);

            // A file that waits for a second person, and every approval refused.
            await editor.SetFourEyesAsync(true, By, Ct);
            await Save("eyes", TestStation.Config("Sixth"));
            errors.AddRange((await editor.ApplySavedAsync(directory, "eyes", By, "Commissioning", Ct)).Errors);
            async Task<string?> StampAsync() => (await overview.CompareAsync("eyes", Ct))!.Stamp;
            string? eyes = await StampAsync();
            AuditActor second = By with { Name = "second" };
            foreach ((string? stamp, AuditActor who) in new (string?, AuditActor)[] { (null, second), ("of another text", second), (eyes, By), (eyes, second with { Via = AuditActor.Key("0a1b") }), (eyes, second), (eyes, second) })
            {
                errors.AddRange((await editor.ApproveAsync("eyes", stamp, who, Ct)).Errors);
            }

            await Save("eyes", TestStation.Config("Seventh"));
            File.Delete(Path.Combine(DraftFolder.DirectoryIn(directory), "eyes.sealed"));
            errors.AddRange((await editor.ApproveAsync("eyes", await StampAsync(), second, Ct)).Errors);

            // A file last saved with a key, whoever approves it.
            using (JsonDocument body = JsonDocument.Parse(StationConfigJson.Serialize(TestStation.Config("Eighth"))))
            {
                await editor.SaveAsync("keyed", body.RootElement, null, By with { Via = AuditActor.Key("0a1b") }, Ct);
            }

            errors.AddRange((await editor.ApproveAsync("keyed", (await overview.CompareAsync("keyed", Ct))!.Stamp, second, Ct)).Errors);

            // A computer that has nothing to keep the data key with.
            using StationEditor keyless = Editor(new StationFolder(directory, new DataSeal(Path.Combine(directory, "keys"), null)), new OneSecret(TestStation.Credential));
            errors.AddRange((await keyless.CreateAsync("Linea9", null, TestStation.Controller, null, By, Ct)).Errors);
            return errors;
        }
        finally
        {
            await supervisor.DisposeAsync();
            audit.Dispose();
            Directory.Delete(directory, recursive: true);
        }
    }

    // Every way the database's answer can differ from what a block names.
    private static async Task<List<ConfigurationError>> SignaturesAsync()
    {
        StationParseResult parsed = StationFile.Parse(InvalidStations.Calling(), TestCatalog.Instance);
        Assert.True(parsed.Succeeded, string.Join("; ", parsed.Errors));
        var secret = new Secret("Server=nowhere;");

        SignatureLookup[] answers =
        [
            new SignatureFound(
            [
                TestStation.Parameter("In", "whole", output: false),
                TestStation.Parameter("WantsOut", "whole", output: true),
                TestStation.Parameter("Wide", "whole", output: false),
                TestStation.Parameter("Guid", "uniqueidentifier", output: false),
                TestStation.Parameter("Out", "whole", output: false),
                TestStation.Parameter("Extra", "whole", output: false)
            ]),
            new SignatureNotFound(),
            new SignatureUnreachable("Connection refused."),
            new SignatureLoginRefused("Login failed for user 'line1'.")
        ];

        List<ConfigurationError> errors = [];
        foreach (SignatureLookup answer in answers)
        {
            SignatureCheckResult result = await new SignatureCheck().CheckAsync(parsed.Station.Asking(new StandInReader(answer)), secret, Ct);
            errors.AddRange(result.Errors.Concat(result.Warnings));
        }

        // A database that never answers within the wait.
        SignatureCheckResult silent = await new SignatureCheck(TimeSpan.FromMilliseconds(100)).CheckAsync(parsed.Station.Asking(new StandInReader(null as SignatureLookup)), secret, Ct);
        errors.AddRange(silent.Warnings);
        return errors;
    }

    // The page's texts by code, as written in the reference language. A text
    // may continue on the line after its key, and holds \" and \\ as escapes.
    private static Dictionary<string, string> PageTexts()
    {
        string reference = File.ReadAllText(Path.Combine(Repository.Root(), "src", "DataRelay.WebStudio", "web", "src", "i18n", "en.ts"));
        return ConfigText().Matches(reference).ToDictionary(
            match => match.Groups["key"].Value,
            match => Regex.Replace(match.Groups["text"].Value, @"\\(.)", "$1"));
    }

    // Mirrors render in web/src/i18n/core.ts: a gap {name} becomes its value,
    // text as it is and a number with the grouping of English and at most
    // three decimals; a gap without a value stays as written. A family of
    // values arrives by name and is itself a word of the page
    // (explainFinding in web/src/useFinding.ts).
    private static string Fill(string text, IReadOnlyDictionary<string, object>? values, Dictionary<string, string> texts)
    {
        return Gap().Replace(text, gap =>
        {
            string name = gap.Groups["name"].Value;
            if (values is null || !values.TryGetValue(name, out object? value))
            {
                return gap.Value;
            }

            return value switch
            {
                string word when name == "family" && texts.TryGetValue("config.family." + word, out string? family) => family,
                string label when name is "protocol" or "provider" or "kept" && texts.TryGetValue(label, out string? piece) => piece,
                string word => word,
                IFormattable number => number.ToString("#,##0.###", CultureInfo.InvariantCulture),
                _ => throw new InvalidOperationException($"The value of {name} reaches the page as neither text nor a number.")
            };
        });
    }

    [GeneratedRegex("^\\s*\"(?<key>(?:config|piece|browse|signature|schema)\\.[^\"]+)\":\\s*(?:\"(?<text>(?:[^\"\\\\]|\\\\.)*)\"|'(?<text>(?:[^'\\\\]|\\\\.)*)')", RegexOptions.Multiline)]
    private static partial Regex ConfigText();

    [GeneratedRegex("\\{(?<name>\\w+)\\}")]
    private static partial Regex Gap();

    // Nothing resolves, and every name is in the state given.
    private sealed class NothingResolved(SealedState state) : ISecretResolver
    {
        public Credential? Resolve(string name) => null;

        public SealedState StateOf(string name) => state;
    }
}
