using System.Net;
using System.Text.Json;
using DataRelay.Engine.Pieces;
using DataRelay.WebStudio.Stations;
using DataRelay.WebStudio.Tests.Hosting;
using Xunit;

namespace DataRelay.WebStudio.Tests.Stations;

// A new station made with fields of its protocol's section chosen, through a
// protocol with one field of two choices.
public sealed class NewStationFieldsTest
{
    private static readonly SectionField Policy = new(
        "policy", "label", null, ["Strong", "Fair"], "None", new Dictionary<string, ProtectionLevel> { ["Strong"] = ProtectionLevel.Highest, ["Fair"] = ProtectionLevel.Standard });

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // A field a person chose is written in the new station's section in
    // place of what the protocol advises. Risk: a choice made on the page,
    // such as how the link is protected, lost when the station is saved.
    [Fact]
    public async Task AChosenField_IsWrittenInTheSection()
    {
        await using StudioHost host = await StudioHost.StartAsync(catalog: TestCatalog.With(fields: [Policy]));
        HttpClient client = await host.AdminAsync();
        HttpResponseMessage created = await CreateAsync(client, new Dictionary<string, string?> { ["policy"] = "Fair" });
        string id = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetString()!;

        JsonElement station = await client.GetFromJsonAsync<JsonElement>($"/api/stations/{id}", Ct);

        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        Assert.Contains("\"policy\": \"Fair\"", station.GetProperty("offline").GetString(), StringComparison.Ordinal);
    }

    // A field the protocol's section does not have, or a value that is not
    // one of its choices, is refused and no station is made. Risk: a draft
    // made with a value nobody could have picked on the page.
    [Theory]
    [InlineData("nope", "Fair", StationErrorCodes.FieldUnknown)]
    [InlineData("policy", "Weak", StationErrorCodes.ChoiceUnknown)]
    public async Task AFieldNobodyCouldPick_IsRefused(string key, string value, string code)
    {
        await using StudioHost host = await StudioHost.StartAsync(catalog: TestCatalog.With(fields: [Policy]));
        HttpClient client = await host.AdminAsync();
        HttpResponseMessage refused = await CreateAsync(client, new Dictionary<string, string?> { [key] = value });
        JsonElement list = await client.GetFromJsonAsync<JsonElement>("/api/stations", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains(code, await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(0, list.GetProperty("stations").GetArrayLength());
    }

    private static Task<HttpResponseMessage> CreateAsync(HttpClient client, Dictionary<string, string?> fields) =>
        StudioHost.PostAsync(client, "/api/stations", new { name = "Linea7", endpoint = "10.9.0.7", controller = TestCatalog.Name, fields });
}
