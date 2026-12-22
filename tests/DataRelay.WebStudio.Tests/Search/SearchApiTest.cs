using System.Net;
using System.Text.Json;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Tests.Hosting;
using Xunit;

namespace DataRelay.WebStudio.Tests.Search;

public sealed class SearchApiTest : IAsyncLifetime
{
    private const string Path = "/api/search";

    private readonly TestAddresses _addresses = SearchStudio.Addresses();
    private StudioHost? _host;
    private HttpClient? _client;

    private StudioHost Host => _host ?? throw new InvalidOperationException("Not started.");

    private HttpClient Client => _client ?? throw new InvalidOperationException("Not started.");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => (_host, _client) = await SearchStudio.StartAsync(_addresses);

    public async ValueTask DisposeAsync()
    {
        if (_host is not null)
        {
            await _host.DisposeAsync();
        }
    }

    // A search begun is read with what it finds, and a request made while it
    // runs begins none; stopped, its results are kept. Each device is told
    // whole, its addresses and its MAC written as people read them.
    [Fact]
    public async Task ASearch_IsBegunReadAndStopped()
    {
        Assert.Equal(JsonValueKind.Null, (await Client.GetFromJsonAsync<JsonElement>(Path, Ct)).GetProperty("search").ValueKind);

        JsonElement first = await StartAsync(Range("10.9.0.1", "10.9.3.255"));
        JsonElement second = await StartAsync();
        JsonElement device = await FoundAsync();
        JsonElement stopped = await AnswerAsync(await StudioHost.PostAsync(Client, $"{Path}/stop"));

        Assert.True(first.GetProperty("began").GetBoolean());
        Assert.False(second.GetProperty("began").GetBoolean());
        Assert.Equal(
            ("Test", "CPU 1", "6ES7", "V1", "press", SearchStudio.DeviceAddress, "02:00:00:00:00:AB", "OutsideNetworks"),
            (Text(device, "controller"), Text(device, "model"), Text(device, "orderNumber"), Text(device, "firmware"), Text(device, "name"), Text(device, "address"), Text(device, "mac"), Text(device, "state")));
        Assert.Equal("Stopped", stopped.GetProperty("search").GetProperty("state").GetString());
        Assert.Equal("Stopped", (await Client.GetFromJsonAsync<JsonElement>(Path, Ct)).GetProperty("search").GetProperty("state").GetString());
    }

    // A device at an address a station's saved file names is that station's,
    // by its name. Risk: a second station made for a PLC already in use.
    [Fact]
    public async Task ADeviceAStationReaches_IsThatStations()
    {
        Host.SealStation("line1", Testing.TestStation.Json("Press").Replace("\"host\": \"plc\"", $"\"host\": \"test://{SearchStudio.DeviceAddress}\"", StringComparison.Ordinal));

        await StartAsync(Range("10.9.0.1", "10.9.0.8"));
        JsonElement device = await FoundAsync();

        Assert.Equal(("Used", "Press"), (Text(device, "state"), Text(device, "station")));
    }

    // The audit log has who began each search and where it goes, and never
    // what was typed for a probe, which reaches the probe alone; a request
    // that begins none leaves no entry. Risk: a plant's network searched with
    // nobody named, or a password kept for good in the log.
    [Fact]
    public async Task ASearchBegun_IsInTheAuditLog_WithoutWhatWasTyped()
    {
        await StartAsync(Range("10.9.0.1", "10.9.0.8"), new { test = new { community = "plant-secret" } });
        await StartAsync();
        await FoundAsync();

        AuditEntry entry = Assert.Single(await Host.Audit.FindAsync(new AuditQuery(Action: AuditAction.DeviceSearchStarted), Ct));
        Assert.Equal((SearchStudio.Integrator, AuditActor.Session), (entry.Actor.Name, entry.Actor.Via));
        Assert.EndsWith("10.9.0.1 - 10.9.0.8", entry.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("plant-secret", JsonSerializer.Serialize(entry), StringComparison.Ordinal);
        Assert.Equal("plant-secret", _addresses.Fields!["community"]);
        Assert.DoesNotContain("plant-secret", await Client.GetStringAsync(Path, Ct), StringComparison.Ordinal);
    }

    // A log that cannot be written keeps a search from beginning: nothing is
    // asked of any address. Risk: the plant's network searched with no trace.
    [Fact]
    public async Task WithNoAuditLog_NothingIsSearched()
    {
        FileStream[] held = [.. Directory.GetFiles(Host.AuditDirectory).Select(file => new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))];
        try
        {
            HttpResponseMessage refused = await StudioHost.PostAsync(Client, Path, new { ranges = Range("10.9.0.1", "10.9.0.8") });

            Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        }
        finally
        {
            foreach (FileStream file in held)
            {
                await file.DisposeAsync();
            }
        }

        Assert.Equal(JsonValueKind.Null, (await Client.GetFromJsonAsync<JsonElement>(Path, Ct)).GetProperty("search").ValueKind);
        Assert.Empty(_addresses.Asked);
    }

    // What no search can take is refused under a code of its own, with the
    // values the page puts in its sentence (the addresses as typed and the
    // most a range holds for a range, the most ranges for too many, the probe
    // and field as probe.field for a field nobody asks), nothing searched and
    // no entry left. Risk: a search that goes elsewhere than the person
    // meant, a typing error swept across a plant, or a refusal that tells the
    // person the wrong address or limit.
    [Theory]
    [InlineData("""{"ranges":[{"first":"10.0.0.2","last":"10.0.0.1"}]}""", "search.rangeBackwards", """{"first":"10.0.0.2","last":"10.0.0.1","max":1024}""")]
    [InlineData("""{"ranges":[{"first":"10.0.0.1","last":"10.0.4.1"}]}""", "search.rangeTooLong", """{"first":"10.0.0.1","last":"10.0.4.1","max":1024}""")]
    [InlineData("""{"ranges":[{"first":"10.1","last":"10.0.0.1"}]}""", "search.rangeNotAddresses", """{"first":"10.1","last":"10.0.0.1","max":1024}""")]
    [InlineData("""{"ranges":[null]}""", "search.rangeNotAddresses", """{"first":"","last":"","max":1024}""")]
    [InlineData("""{"ranges":[{},{},{},{},{},{},{},{},{}]}""", "search.tooManyRanges", """{"max":8}""")]
    [InlineData("""{"fields":{"test":{"other":"x"}}}""", "search.fieldUnknown", """{"field":"test.other"}""")]
    [InlineData("""{"fields":{"nobody":{"community":"x"}}}""", "search.fieldUnknown", """{"field":"nobody.community"}""")]
    public async Task WhatNoSearchCanTake_IsRefused(string body, string code, string values)
    {
        HttpResponseMessage refused = await StudioHost.PostAsync(Client, Path, JsonSerializer.Deserialize<JsonElement>(body));

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        JsonElement refusal = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(code, Text(refusal, "code"));
        Assert.Equal(values, refusal.GetProperty("values").GetRawText());
        Assert.Empty(await Host.Audit.FindAsync(new AuditQuery(Action: AuditAction.DeviceSearchStarted), Ct));
    }

    // A body that types nothing for a probe (its section null) is a search
    // like any other: it begins, and the probe reads its defaults. Risk: a
    // page that sends a probe's section empty as null gets a 500 instead of a
    // search.
    [Fact]
    public async Task AProbeSectionSentAsNull_IsNothingTyped()
    {
        JsonElement started = await StartAsync(Range("10.9.0.1", "10.9.0.8"), new { test = (object?)null });

        Assert.True(started.GetProperty("began").GetBoolean());
    }

    // A search takes exactly as many ranges as the most allowed, eight, and
    // only a ninth is refused. Risk: a limit that counts one too few turns
    // away the plant's last network of eight. Tried with eight valid ranges
    // of two addresses each.
    [Fact]
    public async Task EightRanges_AreAccepted()
    {
        object[] ranges = [.. Enumerable.Range(1, 8).Select(each => new { first = $"10.9.{each}.1", last = $"10.9.{each}.2" })];

        JsonElement started = await StartAsync(ranges);

        Assert.True(started.GetProperty("began").GetBoolean());
    }

    // A probe with several fields accepts a body that types only one of them:
    // a key is unknown only when no field of the probe has it. Risk: a person
    // who types the community alone is refused as typing an unknown field.
    [Fact]
    public async Task OneKnownFieldOfSeveral_IsAccepted()
    {
        JsonElement started = await StartAsync(Range("10.9.0.1", "10.9.0.8"), new { test = new { community = "plant-secret" } });

        Assert.True(started.GetProperty("began").GetBoolean());
    }

    // Reading a search asks for the right to make a station as starting and
    // stopping it do, and a change for the studio's own header too. Risk: the
    // plant's network searched, or shown, to whoever may only look, or a
    // hostile page's request starting one.
    [Fact]
    public async Task OnlyWhoMakesStations_Searches()
    {
        HttpClient observer = await Host.SignedInAsync("Olga", "Olga's long enough secret", Role.Observer);

        Assert.Equal(HttpStatusCode.Forbidden, (await observer.GetAsync(Path, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await StudioHost.PostAsync(observer, Path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await StudioHost.PostAsync(observer, $"{Path}/stop")).StatusCode);
        Assert.False((await Host.ForeignPageOf(Client).PostAsync(Path, null, Ct)).IsSuccessStatusCode);
        Assert.Empty(_addresses.Asked);
    }

    private static object[] Range(string first, string last) => [new { first, last }];

    private static string? Text(JsonElement element, string property) => element.GetProperty(property).GetString();

    private static async Task<JsonElement> AnswerAsync(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private async Task<JsonElement> StartAsync(object[]? ranges = null, object? fields = null) =>
        await AnswerAsync(await StudioHost.PostAsync(Client, Path, new { ranges, fields }));

    // The first device, once the search has found it.
    private async Task<JsonElement> FoundAsync()
    {
        await Eventually.TrueAsync(() => _addresses.Asked.Count > 1);
        JsonElement read = await Client.GetFromJsonAsync<JsonElement>(Path, Ct);
        return Assert.Single(read.GetProperty("search").GetProperty("devices").EnumerateArray());
    }
}
