using System.Net;
using System.Text.Json;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Dispatch;
using DataRelay.Engine.Hosting;
using DataRelay.Engine.Pieces;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Stations;
using DataRelay.WebStudio.Tests.Hosting;
using Xunit;

namespace DataRelay.WebStudio.Tests.Stations;

// What the studio tells the page and an integrator of the pieces compiled
// in: the catalog, and the schema of a transaction for a controller.
public sealed class CatalogTest : IAsyncLifetime
{
    private StudioHost? _host;
    private HttpClient? _client;

    private HttpClient Client => _client ?? throw new InvalidOperationException("Not started.");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = await StudioHost.StartAsync(probes: [new TestProbe { Fields = [new SectionField("community", "label", "hint", ["a", "b"], "a")] }]);
        _client = await _host.AdminAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_host is not null)
        {
            await _host.DisposeAsync();
        }
    }

    // The advanced view completes and checks against it, and an integrator
    // hands it to whatever writes transactions for them: asked for a
    // controller, a tag's type lists that controller's types and only there;
    // asked for none, it lists none; a controller DataRelay does not have is
    // refused under a code of its own. Risk: an editor that offers a type the
    // station's controller does not have, or a schema served for a
    // misspelt controller as if it were one.
    [Fact]
    public async Task TransactionSchema_IsServedToWhoeverReadsTheConfiguration_ForTheControllerNamed()
    {
        IController controller = _host!.Service<PieceCatalog>().Controllers[0];
        HttpResponseMessage response = await Client.GetAsync($"/api/schema/transaction?controller={controller.Name}", Ct);
        JsonElement schema = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        JsonElement neutral = await Client.GetFromJsonAsync<JsonElement>("/api/schema/transaction", Ct);

        Assert.Equal("application/schema+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("DataRelay transaction", schema.GetProperty("title").GetString());
        Assert.Equal(
            controller.Types.All.Select(type => type.Name),
            ReadTag(schema).GetProperty("type").GetProperty("enum").EnumerateArray().Select(name => name.GetString()));
        Assert.False(ReadTag(schema).GetProperty("as").TryGetProperty("enum", out _));
        Assert.False(ReadTag(neutral).GetProperty("type").TryGetProperty("enum", out _));
        HttpResponseMessage unknown = await Client.GetAsync($"/api/schema/transaction?controller={controller.Name.ToLowerInvariant()}", Ct);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal("schema.controllerUnknown", (await unknown.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await _host!.NewClient().GetAsync("/api/schema/transaction", Ct)).StatusCode);
    }

    // Each field of a protocol's section comes with how well each of its
    // choices protects the link, where the protocol says it, and the protocol
    // with what a new station's section holds in each field, one of its
    // choices: told for every protocol compiled in. Risk: a page that ranks
    // the policies by a copy of its own, or shows a new station a choice the
    // server will not write.
    [Fact]
    public void Catalog_TellsEachChoicesProtectionAndWhatANewStationHolds()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        StateJson.Configure(options);
        JsonElement catalog = JsonSerializer.SerializeToElement(StationAnswers.Catalog(EngineSetup.Catalog, new PlcProtocols([])), options);

        foreach ((IPlcProtocol protocol, JsonElement told) in EngineSetup.Catalog.Protocols.Zip(catalog.GetProperty("protocols").EnumerateArray()))
        {
            foreach ((SectionField field, JsonElement each) in protocol.Fields.Zip(told.GetProperty("fields").EnumerateArray()))
            {
                Assert.Equal(
                    field.Protection?.ToDictionary(pair => pair.Key, pair => pair.Value.ToString()),
                    each.GetProperty("protection") is { ValueKind: JsonValueKind.Object } levels
                        ? levels.EnumerateObject().ToDictionary(level => level.Name, level => level.Value.GetString()!)
                        : null);
                Assert.Contains(told.GetProperty("advised").GetProperty(field.Key).GetString(), field.Choices);
            }
        }

        JsonElement opcUa = catalog.GetProperty("protocols").EnumerateArray().Single(protocol => protocol.GetProperty("name").GetString() == "opcUa");
        Assert.Equal("Basic256Sha256", opcUa.GetProperty("advised").GetProperty("securityPolicy").GetString());
        Assert.Equal("Highest", opcUa.GetProperty("fields")[0].GetProperty("protection").GetProperty("Aes256Sha256RsaPss").GetString());
    }

    private static string Field(JsonElement field) =>
        $"{field.GetProperty("key").GetString()}:{field.GetProperty("path").GetString()}:{field.GetProperty("label").GetString()}:"
        + $"{field.GetProperty("hint").GetString()}:{string.Join("|", field.GetProperty("choices").EnumerateArray().Select(choice => choice.GetString()))}:"
        + $"{field.GetProperty("unset").GetString()}";

    // The page makes and edits a station with what the catalog says of its
    // pieces: every controller with its label and every type it has, whether
    // each takes a length and the longest, every protocol with its label, the
    // path of its section, the controllers it speaks to, the most elements of
    // an array it carries, the intervals an Overclock reads at, whether it
    // finds a text's length and keeps PLC certificates at work, and the fields
    // of its section, each with the path its problems carry, and every
    // provider with its label, the path of its section and the label of its
    // parameters' type, and every probe with its label and what it asks for a
    // search; to every account signed in, an auditor's too, and to
    // nobody else. The test host's protocols find lengths and keep
    // certificates, checked first so that the comparison is not one of two
    // falses.
    // Risk: a page that keeps its own copy of a controller's types, a
    // protocol's limits, capabilities and fields or a provider's words, which
    // a new piece would leave behind; or an account that may read the audit
    // log or the certificates but not the configuration, shown the pieces
    // under the file's names instead of their labels.
    [Fact]
    public async Task Catalog_TellsThePageEachPieceAsItIsShownAndSet()
    {
        JsonElement catalog = await Client.GetFromJsonAsync<JsonElement>("/api/catalog", Ct);

        Assert.Equal(
            _host!.Service<PieceCatalog>().Controllers.Select(controller => (controller.Name, controller.Label, string.Join(",", controller.Types.All.Select(type => $"{type.Name}:{type.TakesLength}:{type.LongestText}")))),
            catalog.GetProperty("controllers").EnumerateArray().Select(controller => (
                controller.GetProperty("name").GetString()!,
                controller.GetProperty("label").GetString()!,
                string.Join(",", controller.GetProperty("types").EnumerateArray().Select(type =>
                    $"{type.GetProperty("name").GetString()}:{type.GetProperty("takesLength").GetBoolean()}:{(type.GetProperty("longestText").ValueKind == JsonValueKind.Null ? "" : type.GetProperty("longestText").GetInt32())}")))));
        PieceCatalog pieces = _host!.Service<PieceCatalog>();
        PlcProtocols running = _host!.Service<PlcProtocols>();
        Assert.All(pieces.Protocols, protocol => Assert.True(running.Of(protocol) is { LengthProbe: not null, Certificates: not null }));
        Assert.Equal(
            pieces.Protocols.Select(protocol => (
                protocol.Name,
                protocol.Label,
                PlcLinkParser.SectionPath(protocol),
                string.Join(",", pieces.Controllers.Where(controller => pieces.Connects(protocol, controller)).Select(controller => controller.Name)),
                protocol.MostArrayElements,
                string.Join(",", protocol.OverclockIntervals),
                running.Of(protocol)!.LengthProbe is not null,
                running.Of(protocol)!.Certificates is not null,
                string.Join(",", protocol.Fields.Prepend(protocol.Address).Select(field =>
                    $"{field.Key}:{PlcLinkParser.FieldPath(protocol, field)}:{field.Label}:{field.Hint}:{string.Join("|", field.Choices)}:{field.Unset}")))),
            catalog.GetProperty("protocols").EnumerateArray().Select(protocol => (
                protocol.GetProperty("name").GetString()!,
                protocol.GetProperty("label").GetString()!,
                protocol.GetProperty("path").GetString()!,
                string.Join(",", protocol.GetProperty("controllers").EnumerateArray().Select(controller => controller.GetString())),
                protocol.GetProperty("mostArrayElements").GetInt32(),
                string.Join(",", protocol.GetProperty("overclockIntervals").EnumerateArray().Select(interval => interval.GetInt32())),
                protocol.GetProperty("findsLength").GetBoolean(),
                protocol.GetProperty("keepsCertificates").GetBoolean(),
                string.Join(",", protocol.GetProperty("fields").EnumerateArray().Prepend(protocol.GetProperty("address")).Select(Field)))));
        Assert.Equal(
            pieces.Providers.Select(provider => (provider.Name, provider.Label, DatabaseLinkParser.SectionPath(provider), provider.Types.Label)),
            catalog.GetProperty("providers").EnumerateArray().Select(provider => (
                provider.GetProperty("name").GetString()!,
                provider.GetProperty("label").GetString()!,
                provider.GetProperty("path").GetString()!,
                provider.GetProperty("parameterType").GetString()!)));
        Assert.NotEmpty(pieces.Probes);
        Assert.Equal(
            pieces.Probes.Select(probe => (probe.Name, probe.Label, string.Join(",", probe.Fields.Select(field =>
                $"{field.Key}:{field.Label}:{field.Hint}:{string.Join("|", field.Choices)}:{field.Unset}")))),
            catalog.GetProperty("probes").EnumerateArray().Select(probe => (
                probe.GetProperty("name").GetString()!,
                probe.GetProperty("label").GetString()!,
                string.Join(",", probe.GetProperty("fields").EnumerateArray().Select(field =>
                    $"{field.GetProperty("key").GetString()}:{field.GetProperty("label").GetString()}:{field.GetProperty("hint").GetString()}:"
                    + $"{string.Join("|", field.GetProperty("choices").EnumerateArray().Select(choice => choice.GetString()))}:{field.GetProperty("unset").GetString()}")))));
        Assert.Equal(HttpStatusCode.Unauthorized, (await _host!.NewClient().GetAsync("/api/catalog", Ct)).StatusCode);
        HttpClient auditor = await _host!.SignedInAsync("Auditor", "a long enough secret", Role.Auditor);
        Assert.Equal(HttpStatusCode.OK, (await auditor.GetAsync("/api/catalog", Ct)).StatusCode);
    }

    private static JsonElement ReadTag(JsonElement schema) =>
        schema.GetProperty("properties").GetProperty("steps").GetProperty("items").GetProperty("properties")
            .GetProperty("read").GetProperty("properties").GetProperty("tags").GetProperty("items").GetProperty("properties");
}
