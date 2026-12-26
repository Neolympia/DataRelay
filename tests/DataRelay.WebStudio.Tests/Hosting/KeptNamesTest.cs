using System.Net;
using System.Text;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Tests.Access;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

public sealed class KeptNamesTest
{
    // An account kept under a name a new one could not take goes on working,
    // and is changed and removed through the routes like any other: tried
    // with a slash in the name, which a path carries as %2F. Risk: DataRelay
    // refusing to start on its own accounts, or a person who left whose
    // account nobody can take away.
    [Fact]
    public async Task AnAccountNamedWithASlash_StillWorks_AndCanBeRemoved()
    {
        await using StudioHost host = await StudioHost.StartAsync(stations =>
        {
            string data = Directory.GetParent(stations)!.FullName;
            string hash = PasswordHasher.Hash(StudioHost.AdminPassword, CheapHashing.Iterations);
            AccessSetup.FolderIn(data, new DataSeal(Path.Combine(data, "secrets"), new PlainKeyKeeper(), stations)).Write(
                UserStore.FileName,
                Encoding.UTF8.GetBytes($$"""{"schemaVersion":1,"users":[{"name":"{{StudioHost.AdminName}}","role":"Owner","grants":[],"passwordHash":"{{hash}}","stamp":"s"},{"name":"line/backup","role":"Observer","grants":[],"passwordHash":"{{hash}}","stamp":"s"}]}"""));
            return Task.CompletedTask;
        });
        HttpClient owner = host.NewClient();
        await StudioHost.PostAsync(owner, "/api/access/sign-in", new { name = StudioHost.AdminName, password = StudioHost.AdminPassword });

        HttpResponseMessage theirs = await StudioHost.PostAsync(host.NewClient(), "/api/access/sign-in", new { name = "line/backup", password = StudioHost.AdminPassword });
        HttpResponseMessage changed = await StudioHost.PostAsync(owner, "/api/users/line%2Fbackup/password", new { password = "another long secret" });
        HttpResponseMessage removed = await owner.DeleteAsync("/api/users/line%2Fbackup", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, theirs.StatusCode);
        Assert.True(changed.IsSuccessStatusCode);
        Assert.True(removed.IsSuccessStatusCode);
        Assert.Null(host.Users.Find("line/backup"));
    }
}
