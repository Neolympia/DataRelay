using System.Net;
using System.Text.Json;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Tests.Hosting;
using DataRelay.WebStudio.Tests.Mcp;
using DataRelay.WebStudio.Unlock;
using Microsoft.Extensions.Logging;
using Xunit;
using static DataRelay.WebStudio.Tests.Commands.CommandRun;

namespace DataRelay.WebStudio.Tests.Access;

// An owner's password set by whoever administers the computer, when no owner
// can sign in any more.
public sealed class OwnerRecoveryTest
{
    private const string Owner = StudioHost.AdminName;
    private const string Chosen = "the owner's new long password";
    private const string Route = "/api/access/recover";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // From a terminal on the local channel, with nobody signed in, an owner's
    // password is set, whatever the case of the name typed: the old one no
    // longer signs in, the new one does, the sessions open before are closed,
    // and the role stays. The audit log holds it under an action of its own,
    // with the system's account at the channel's other end and no DataRelay
    // account. Without it, one forgotten password would cost every account of
    // the installation; without the entry, a computer's administrator could
    // become an owner unseen.
    [Fact]
    public async Task FromATerminal_AnOwnersPasswordIsSet_AndTheLogSaysWhoDidIt()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        HttpClient before = await host.AdminAsync();

        Run recovered = await RunAsync(host, ["accounts", "recover", Owner.ToUpperInvariant()], Chosen, Chosen);
        AuditEntry entry = (await host.Audit.FindAsync(new AuditQuery(), Ct))[0];

        Assert.Equal((ExitCode.Done, 2), (recovered.Exit, recovered.Asked));
        Assert.Null(host.Users.SignIn(Owner, StudioHost.AdminPassword));
        Assert.Equal(Role.Owner, host.Users.SignIn(Owner, Chosen)?.Role);
        Assert.Equal(HttpStatusCode.Unauthorized, (await before.GetAsync("/api/state", Ct)).StatusCode);
        Assert.Equal((AuditAction.OwnerRecovered, Owner), (entry.Action, entry.Target));
        Assert.Equal((null, AuditActor.Terminal), (entry.Actor.Name, entry.Actor.Via));
        Assert.StartsWith("local channel", entry.Actor.Address, StringComparison.Ordinal);
    }

    // Anywhere but on the local channel the recovery is refused with 403
    // access.recoverFromTerminal and changes nothing: over loopback with
    // nobody signed in, by the owner's own session, and through a proxy.
    // Every account of the computer reaches loopback, and an undeclared proxy
    // there carries the whole network: any of them could make themselves an
    // owner.
    [Fact]
    public async Task OutsideTheLocalChannel_ItIsRefused()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        HttpClient owner = await host.AdminAsync();
        var body = new { name = Owner, password = Chosen };

        HttpResponseMessage[] refused =
        [
            await StudioHost.PostAsync(host.NewClient(), Route, body),
            await StudioHost.PostAsync(owner, Route, body),
            await StudioHost.PostAsync(host.NewClient(), Route, body, forwardedFor: "10.9.9.9", forwardedProto: "https")
        ];

        foreach (HttpResponseMessage response in refused)
        {
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        Assert.Equal("access.recoverFromTerminal", (await refused[0].Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
        Assert.NotNull(host.Users.SignIn(Owner, StudioHost.AdminPassword));
    }

    // Only an owner is recovered: an administrator's name and one nobody has
    // are refused alike, the refusal names the owners there are, nothing is
    // recorded and no account changes or appears. Anybody else's password is
    // set by whoever manages them, under their own name in the log; and
    // whoever recovers an installation of somebody else's may not know what
    // its owner is called.
    [Theory]
    [InlineData("Ada")]
    [InlineData("Nobody")]
    public async Task AnybodyButAnOwner_IsRefused_NamingTheOwners(string name)
    {
        await using StudioHost host = await StudioHost.StartAsync();
        await host.SignedInAsync("Ada", "Ada's long enough secret", Role.Administrator);
        long last = (await host.Audit.FindAsync(new AuditQuery(), Ct))[0].Sequence;

        Run refused = await RunAsync(host, ["accounts", "recover", name], Chosen, Chosen);

        Assert.Equal(ExitCode.Declined, refused.Exit);
        Assert.Contains($"the owners are: {Owner}.", refused.Error, StringComparison.Ordinal);
        Assert.Equal([Owner, "Ada"], host.Users.All.Select(user => user.Name));
        Assert.Null(host.Users.SignIn("Ada", Chosen));
        Assert.Equal(last, (await host.Audit.FindAsync(new AuditQuery(), Ct))[0].Sequence);
    }

    // The store itself sets no password this way but an owner's, whatever its
    // caller checked before: an owner whose role is lowered between the check
    // and the change is refused in the change's own turn. Otherwise a
    // recovery could race a change of role and set anybody's password.
    [Fact]
    public async Task TheStore_RefusesAnybodyButAnOwner()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        await host.SignedInAsync("Ada", "Ada's long enough secret", Role.Administrator);

        AccountRefusedException refused = await Assert.ThrowsAsync<AccountRefusedException>(
            () => host.Users.RecoverOwnerAsync("Ada", Chosen, new AuditActor(null, AuditActor.Terminal, null), Ct));

        Assert.Equal("users.notAnOwner", refused.Code);
        Assert.Null(host.Users.SignIn("Ada", Chosen));
    }

    // A password too short is refused as for any account, and the old one
    // stays. The way back in must not leave the most powerful account with
    // the weakest password.
    [Fact]
    public async Task AShortPassword_IsRefused()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        await host.AdminAsync();

        Run refused = await RunAsync(host, ["accounts", "recover", Owner], "short", "short");

        Assert.Equal(ExitCode.Declined, refused.Exit);
        Assert.NotNull(host.Users.SignIn(Owner, StudioHost.AdminPassword));
    }

    // The wrong passwords typed on this computer's page before the recovery
    // no longer keep the owner out: with the page shut for their name, the
    // new password signs in at once. Otherwise the person who has just
    // recovered would be told to wait, and take the recovery for failed.
    [Fact]
    public async Task TheWrongPasswordsBefore_AreForgiven()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        await host.AdminAsync();
        for (int wrong = 0; wrong < SignInThrottle.AllowedForNameFromAddress; wrong++)
        {
            await SignInAsync(host, "a wrong guess");
        }

        HttpResponseMessage shut = await SignInAsync(host, StudioHost.AdminPassword);
        await RunAsync(host, ["accounts", "recover", Owner], Chosen, Chosen);
        HttpResponseMessage open = await SignInAsync(host, Chosen);

        Assert.Equal(HttpStatusCode.TooManyRequests, shut.StatusCode);
        Assert.Equal(HttpStatusCode.OK, open.StatusCode);
    }

    // With the data key under passwords, the owner's slot is written anew
    // under the new password, also when it is the only one: the new password
    // unlocks the key, the old one does not. Taken away as when somebody else
    // sets a password, the last slot would refuse the recovery to the very
    // installation that needs it; left as it was, the next restart would ask
    // for the forgotten password.
    [Fact]
    public async Task TheOnlySlotOfTheDataKey_FollowsTheNewPassword()
    {
        await using StudioHost host = await StudioHost.StartAsync(slotKeeper: new SlotKeeper(new PlainKeyKeeper()));
        HttpClient admin = await host.AdminAsync();
        await StudioHost.PostAsync(admin, "/api/key-passwords/on", new { password = StudioHost.AdminPassword });

        Run recovered = await RunAsync(host, ["accounts", "recover", Owner], Chosen, Chosen);
        byte[] slots = await File.ReadAllBytesAsync(host.Seal.KeyFile!, Ct);

        Assert.Equal(ExitCode.Done, recovered.Exit);
        Assert.Equal(1, KeySlots.Count(slots));
        Assert.Equal(Owner, CheapHashing.KeySlots.Open(slots, Owner, new Secret(Chosen))?.Name);
        Assert.Null(CheapHashing.KeySlots.Open(slots, Owner, new Secret(StudioHost.AdminPassword)));
    }

    // Before the first account the command asks for no password and points to
    // setup: there is no owner to recover, and a password typed twice in vain
    // would only hide what to do.
    [Fact]
    public async Task BeforeTheFirstAccount_ItPointsToSetup()
    {
        await using StudioHost host = await StudioHost.StartAsync();

        Run refused = await RunAsync(host, ["accounts", "recover", Owner], Chosen, Chosen);

        Assert.Equal((ExitCode.Declined, 0), (refused.Exit, refused.Asked));
        Assert.Contains("DataRelay setup", refused.Error, StringComparison.Ordinal);
    }

    // A recovery done is a warning in the process logs, and one refused is
    // not: whoever watches the computer's events, not DataRelay's audit log,
    // must see the most powerful account change hands.
    [Fact]
    public async Task ARecovery_IsAWarningInTheLogs()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        await host.AdminAsync();
        using var logs = new CapturedLogs();
        using var factory = new LoggerFactory([logs]);
        var recovery = new OwnerRecovery(host.Users, host.Service<IAdministratorSlots>(), host.Service<SignInThrottle>(), factory.CreateLogger<OwnerRecovery>());
        var by = new AuditActor(null, AuditActor.Terminal, null);

        Reply refused = await recovery.RunAsync("Nobody", Chosen, by, Ct);
        Assert.Empty(logs.Entries);
        Reply done = await recovery.RunAsync(Owner, Chosen, by, Ct);

        Assert.Equal((true, false), (refused.Failed, done.Failed));
        Assert.Equal(LogLevel.Warning, Assert.Single(logs.Entries).Level);
    }

    private static Task<HttpResponseMessage> SignInAsync(StudioHost host, string password) =>
        StudioHost.PostAsync(host.NewClient(), "/api/access/sign-in", new { name = Owner, password });
}
