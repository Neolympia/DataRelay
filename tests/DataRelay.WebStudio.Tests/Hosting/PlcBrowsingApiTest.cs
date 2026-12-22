using System.Net;
using System.Text.Json;
using DataRelay.Contracts;
using DataRelay.WebStudio.Access;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

// Browsing the stations' PLCs over HTTP, through the real studio, against the
// test protocol's PLCs, which never answer: who may, and what each answer
// looks like to the page. The real browser is tried on the bench in the
// engine's smoke tests.
public sealed class PlcBrowsingApiTest : IAsyncLifetime
{
    // A PLC of the test protocol, switched off as all of them are.
    private const string Off = "10.0.0.1";

    private StudioHost _host = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = await StudioHost.StartAsync(async stations =>
        {
            await File.WriteAllTextAsync(Path.Combine(stations, "line1.json"), StationConfigJson.Serialize(TestStation.Config().ReachedAt(Off)), Ct);
            await File.WriteAllTextAsync(Path.Combine(stations, "line2.json"), StationConfigJson.Serialize(TestStation.Config("Linea2").ReachedAt("")), Ct);
        });
    }

    public async ValueTask DisposeAsync() => await _host.DisposeAsync();

    // Browsing takes the right to edit, not only to look: it is there to
    // fill a block, and it opens one of the PLC's few sessions. An observer
    // is refused the list and a level.
    [Fact]
    public async Task AnObserver_CannotBrowse()
    {
        HttpClient observer = await _host.SignedInAsync("olga", StudioHost.AdminPassword, Role.Observer);

        HttpResponseMessage list = await observer.GetAsync("/api/plcs", Ct);
        HttpResponseMessage level = await observer.GetAsync("/api/plcs/line1/children", Ct);

        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (list.StatusCode, level.StatusCode));
    }

    // The list names every saved station with its endpoint and state by
    // name: one whose PLC does not answer is unreachable, one with no
    // endpoint has no link. A number for the state would let a renamed one
    // paint the wrong colour without breaking anything.
    [Fact]
    public async Task TheList_NamesEveryStation_WithItsState()
    {
        HttpClient integrator = await _host.SignedInAsync("ivo", StudioHost.AdminPassword, Role.Integrator);

        HttpResponseMessage response = await integrator.GetAsync("/api/plcs", Ct);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            [$"line1 Linea1 {Off} Unreachable", "line2 Linea2  NoLink"],
            body.GetProperty("plcs").EnumerateArray().Select(plc =>
                $"{plc.GetProperty("id")} {plc.GetProperty("name")} {plc.GetProperty("endpoint")} {plc.GetProperty("state")}"));
    }

    // Each refusal has its own code and status: a PLC that does not answer
    // is a 502, a file with no usable link a 422, a station with no file a
    // 404. Mixing them up would send the person to the network for a typo
    // in the file, or the reverse.
    [Theory]
    [InlineData("line1", HttpStatusCode.BadGateway, "browse.unreachable")]
    [InlineData("line2", HttpStatusCode.UnprocessableEntity, "browse.noPlcLink")]
    [InlineData("nowhere", HttpStatusCode.NotFound, "browse.noStation")]
    public async Task EachRefusal_HasItsCodeAndStatus(string station, HttpStatusCode status, string code)
    {
        HttpClient integrator = await _host.SignedInAsync("ivo", StudioHost.AdminPassword, Role.Integrator);

        HttpResponseMessage response = await integrator.GetAsync($"/api/plcs/{station}/children", Ct);
        JsonElement refusal = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

        Assert.Equal((status, code), (response.StatusCode, refusal.GetProperty("code").GetString()));
    }

    // Finding a string's length sends writes the PLC refuses, so it takes
    // the right to operate the stations as well as to edit: an operator,
    // who may operate but not edit, is refused, and so is a request without
    // the studio's own header, as any change is. No built-in role edits
    // without operating, so that half is held by the endpoint alone. Risk:
    // writes sent to a plant by someone only allowed to watch or operate
    // it, or by another page open in the same browser.
    [Fact]
    public async Task TheLength_TakesTheRightToOperateAndTheStudiosHeader()
    {
        HttpClient operatorClient = await _host.SignedInAsync("otto", StudioHost.AdminPassword, Role.Operator);
        HttpClient integrator = await _host.SignedInAsync("ivo", StudioHost.AdminPassword, Role.Integrator);

        HttpResponseMessage refused = await StudioHost.PostAsync(operatorClient, "/api/plcs/line1/length", new { address = "\"X\"" });
        HttpResponseMessage headless = await _host.ForeignPageOf(integrator).PostAsJsonAsync("/api/plcs/line1/length", new { address = "\"X\"" }, Ct);

        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (refused.StatusCode, headless.StatusCode));
    }

    // Each refusal of a length has its code and status, as a level's: a PLC
    // that does not answer is a 502, a file with no usable link a 422, a
    // station with no file a 404, and a request naming no address is an
    // unknown node, refused before the log or the PLC. Risk: the page
    // sending the person to the network for a typo in the file, or a
    // question logged that names no variable.
    [Theory]
    [InlineData("line1", "\"X\"", HttpStatusCode.BadGateway, "browse.unreachable")]
    [InlineData("line2", "\"X\"", HttpStatusCode.UnprocessableEntity, "browse.noPlcLink")]
    [InlineData("nowhere", "\"X\"", HttpStatusCode.NotFound, "browse.noStation")]
    [InlineData("line1", " ", HttpStatusCode.NotFound, "browse.nodeUnknown")]
    public async Task EachLengthRefusal_HasItsCodeAndStatus(string station, string address, HttpStatusCode status, string code)
    {
        HttpClient integrator = await _host.SignedInAsync("ivo", StudioHost.AdminPassword, Role.Integrator);

        HttpResponseMessage response = await StudioHost.PostAsync(integrator, $"/api/plcs/{station}/length", new { address });
        JsonElement refusal = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

        Assert.Equal((status, code), (response.StatusCode, refusal.GetProperty("code").GetString()));
    }
}
