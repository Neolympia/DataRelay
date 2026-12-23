using System.Net;
using System.Text.Json;
using DataRelay.Contracts;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Stations;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

// Four eyes over HTTP: who turns them on, who approves, and how many can.
public sealed class FourEyesApiTest : AdminSessionTest
{
    private const string Password = "a long enough secret";

    // Whoever sees the stations sees whether four eyes are on, and an owner
    // alone turns them on or off. Tried with every other role. Risk: one of
    // the two people doing without the other.
    [Fact]
    public async Task OnlyAnOwner_TurnsFourEyes()
    {
        HttpClient owner = await Host.SignedInAsync("Boss", Password, Role.Owner);
        foreach (Role role in Enum.GetValues<Role>().Except([Role.Owner]))
        {
            HttpClient other = await Host.SignedInAsync(role.ToString(), Password, role);
            Assert.Equal(role == Role.Auditor ? HttpStatusCode.Forbidden : HttpStatusCode.OK, (await other.GetAsync("/api/four-eyes", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await StudioHost.PostAsync(other, "/api/four-eyes/on")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await StudioHost.PostAsync(other, "/api/four-eyes/off")).StatusCode);
        }

        Assert.True(await OnAsync(await StudioHost.PostAsync(owner, "/api/four-eyes/on")));
        Assert.True(await OnAsync(await owner.GetAsync("/api/four-eyes", Ct)));
        Assert.False(await OnAsync(await StudioHost.PostAsync(owner, "/api/four-eyes/off")));
    }

    // Approving is the integrators' and those above, and of whoever has the
    // permission, an observer included; a service's key does not approve,
    // even with a role that may. The count of who can is of people alone.
    // Risk: the one person of the night shift who may look and approve kept
    // out, or an installation told that two can approve when one is a system.
    [Fact]
    public async Task ApprovingTakesThePower_AndAPerson()
    {
        int before = await ApproversAsync();
        HttpClient observer = await Host.SignedInAsync("Watcher", Password, Role.Observer);
        HttpClient second = await Host.SignedInAsync("Second", Password, Role.Observer, Grant.ApproveStations);
        HttpClient service = Host.WithKey(await StudioHost.NewServiceKeyAsync(Admin, "Robot", "Integrator"));
        Host.SealStation("line1", StationConfigJson.Serialize(TestStation.Config()));
        using JsonDocument station = JsonDocument.Parse(StationConfigJson.Serialize(TestStation.Config("Renamed")));
        Assert.Equal(HttpStatusCode.OK, (await Admin.PutAsJsonAsync("/api/stations/line1", station.RootElement, Ct)).StatusCode);
        string stamp = (await Admin.GetFromJsonAsync<JsonElement>("/api/stations/line1/compare", Ct)).GetProperty("stamp").GetString()!;

        Assert.Equal(before + 1, await ApproversAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await StudioHost.PostAsync(observer, "/api/stations/line1/approve", new { stamp })).StatusCode);
        HttpResponseMessage byKey = await StudioHost.PostAsync(service, "/api/stations/line1/approve", new { stamp });
        Assert.Equal(HttpStatusCode.Conflict, byKey.StatusCode);
        Assert.Contains(StationErrorCodes.ApprovedByAPerson, await byKey.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await StudioHost.PostAsync(second, "/api/stations/line1/approve", new { stamp })).StatusCode);
    }

    private async Task<int> ApproversAsync() =>
        (await Admin.GetFromJsonAsync<JsonElement>("/api/four-eyes", Ct)).GetProperty("approvers").GetInt32();

    private static async Task<bool> OnAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("on").GetBoolean();
    }
}
