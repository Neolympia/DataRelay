using System.Net;
using System.Text.Json;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

// The studio with the HTTPS side up and an administrator signed in, or an owner
// where the test needs one, which is where every test of a copy starts; and the
// password refusals both kinds of copy share.
public abstract class SignedInAdministrator : IAsyncLifetime
{
    protected const string AdminName = "Accounts";
    protected const string AccountPassword = "a long enough secret";

    private StudioHost? _host;
    private HttpClient? _admin;

    internal StudioHost Host => _host ?? throw new InvalidOperationException("Not started.");

    protected HttpClient Admin => _admin ?? throw new InvalidOperationException("Not started.");

    protected virtual Role SignedInAs => Role.Administrator;

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = await StudioHost.StartAsync(https: true);
        _admin = await _host.SignedInAsync(AdminName, AccountPassword, SignedInAs);
    }

    public async ValueTask DisposeAsync()
    {
        if (_host is not null)
        {
            await _host.DisposeAsync();
        }

        GC.SuppressFinalize(this);
    }

    protected async Task<long> NewestSequenceAsync() =>
        (await Host.Audit.FindAsync(new AuditQuery(), Ct)).Max(entry => entry.Sequence);

    // Passwords of every way of breaking the rules go to the path, each refused
    // with the code and every rule it breaks, and the log gains nothing.
    protected async Task AssertPasswordsAreRefusedAsync(string path, string code, bool noneAllowed = false)
    {
        long before = await NewestSequenceAsync();
        (string Password, string[] Problems)[] cases =
        [
            .. noneAllowed ? [] : new (string, string[])[] { (string.Empty, ["tooShort"]) },
            ("short", ["tooShort", "noUppercase", "noDigit", "noOther"]),
            ($"Forno {AdminName.ToUpperInvariant()} 3: ferma!", ["contextWord"]),
            ($"Forno {Environment.MachineName.ToLowerInvariant()} 3: Ferma!", ["contextWord"]),
        ];

        foreach ((string password, string[] problems) in cases)
        {
            HttpResponseMessage response = await StudioHost.PostAsync(Admin, path, new { password });

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            JsonElement refusal = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal(code, refusal.GetProperty("code").GetString());
            Assert.Equal(problems, refusal.GetProperty("values").GetProperty("problems").EnumerateArray().Select(each => each.GetString()!));
        }

        Assert.Equal(before, await NewestSequenceAsync());
    }
}
