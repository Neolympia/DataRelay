using System.Net;
using System.Text.Json;
using DataRelay.WebStudio.Tests.Hosting;
using Xunit;

namespace DataRelay.WebStudio.Tests.Search;

// Asking what answers at an address typed for a new station, through a
// protocol whose server answers at one address and offers one choice there.
public sealed class KnockApiTest : IAsyncLifetime
{
    private const string Path = "/api/search/knock";
    private const string Answering = "10.9.0.7";

    private readonly TestKnock _knock = new(IPAddress.Parse(Answering)) { Offers = new Dictionary<string, IReadOnlyList<string>> { ["policy"] = ["Strong"] } };
    private StudioHost? _host;
    private HttpClient? _client;

    private HttpClient Client => _client ?? throw new InvalidOperationException("Not started.");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => (_host, _client) = await SearchStudio.StartAsync(SearchStudio.Addresses(), _knock);

    public async ValueTask DisposeAsync()
    {
        if (_host is not null)
        {
            await _host.DisposeAsync();
        }
    }

    // An address typed by a person is asked through the protocol named, and
    // what its server answered comes back as a device found by the search
    // shows it, with the choices the server offers; where nothing answers
    // the answer is none. Risk: a PLC entered by hand offered choices its
    // server refuses, or a silence taken for an answer.
    [Fact]
    public async Task ATypedAddress_IsAskedThroughTheProtocol()
    {
        JsonElement answered = await KnockAsync(Answering);
        JsonElement silent = await KnockAsync("10.9.0.8");

        Assert.Equal(TestKnock.Port, answered.GetProperty("port").GetInt32());
        Assert.Equal(["Strong"], answered.GetProperty("offered").GetProperty("policy").EnumerateArray().Select(each => each.GetString()));
        Assert.Equal(JsonValueKind.Null, silent.ValueKind);
        Assert.Equal([IPAddress.Parse(Answering), IPAddress.Parse("10.9.0.8")], _knock.Knocked);
    }

    // A protocol the catalog does not have, or no address, is refused with
    // its reason before anything is sent. Risk: a request that knocks
    // nowhere and answers as if nothing were there.
    [Theory]
    [InlineData("""{"protocol":"nope","address":"10.9.0.7"}""", "search.protocolUnknown")]
    [InlineData("""{"protocol":"test","address":" "}""", "search.addressMissing")]
    public async Task AnAskThatNamesNothing_IsRefused(string body, string code)
    {
        HttpResponseMessage response = await StudioHost.PostAsync(Client, Path, JsonElement.Parse(body));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
        Assert.Empty(_knock.Knocked);
    }

    private async Task<JsonElement> KnockAsync(string address)
    {
        HttpResponseMessage response = await StudioHost.PostAsync(Client, Path, new { protocol = TestCatalog.Section, address });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("answer");
    }
}
