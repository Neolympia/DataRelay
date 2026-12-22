using System.Net;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Hosting;
using DataRelay.WebStudio.Tests.Access;
using DataRelay.WebStudio.Tests.Hosting;
using DataRelay.WebStudio.Unlock;
using Xunit;

namespace DataRelay.WebStudio.Tests.Unlock;

public sealed class KeyPasswordsApiTest
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Turning the passwords on takes the administrator's capability, a
    // request from this computer and the administrator's own password typed
    // again: refused to an integrator, to a request a trusted proxy carried
    // over HTTPS from the network, and to a wrong password, with the key's file as it was. With all three the
    // file holds the administrator's slot, which opens with that password
    // and that name, the log names who, and the studio keeps running on the
    // key it holds. Any one missing would let a session left open, or a
    // reader on the network, stop the plant at the next restart.
    [Fact]
    public async Task TurningOn_NeedsTheAdministrator_ThisComputer_AndTheirPassword()
    {
        await using StudioHost host = await StudioHost.StartAsync(proxies: TrustedProxies.Parse("127.0.0.1", out _), slotKeeper: new SlotKeeper(new PlainKeyKeeper()));
        HttpClient admin = await host.AdminAsync();
        HttpClient integrator = await host.SignedInAsync("Ivo", "Ivo's long enough secret", Role.Integrator);
        string keyFile = host.Seal.KeyFile!;
        byte[] before = await File.ReadAllBytesAsync(keyFile, Ct);

        Assert.Equal(HttpStatusCode.Forbidden, (await TurnAsync(integrator, "on", "Ivo's long enough secret")).StatusCode);
        HttpResponseMessage forwarded = await StudioHost.PostAsync(admin, "/api/key-passwords/on", new { password = StudioHost.AdminPassword }, forwardedFor: "203.0.113.7", forwardedProto: "https");
        Assert.Equal(HttpStatusCode.Forbidden, forwarded.StatusCode);
        Assert.Contains("keyPasswords.thisComputerOnly", await forwarded.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        HttpResponseMessage wrong = await TurnAsync(admin, "on", "not the password");
        Assert.Equal(HttpStatusCode.Forbidden, wrong.StatusCode);
        Assert.Contains("access.wrongCredentials", await wrong.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(before, await File.ReadAllBytesAsync(keyFile, Ct));

        Assert.Equal(HttpStatusCode.OK, (await TurnAsync(admin, "on", StudioHost.AdminPassword)).StatusCode);

        byte[] slots = await File.ReadAllBytesAsync(keyFile, Ct);
        Assert.True(KeySlots.Carries(slots));
        Assert.Equal(StudioHost.AdminName, CheapHashing.KeySlots.Open(slots, StudioHost.AdminName, new Secret(StudioHost.AdminPassword))?.Name);
        Assert.Equal(DataKeyState.Usable, host.Seal.KeyState);
        AuditEntry entry = (await host.Audit.FindAsync(new AuditQuery(), Ct))[0];
        Assert.Equal(AuditAction.KeyPasswordsOn, entry.Action);
        Assert.Equal(StudioHost.AdminName, entry.Target);
        HttpResponseMessage again = await TurnAsync(admin, "on", StudioHost.AdminPassword);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Contains("keyPasswords.alreadyOn", await again.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    // Turning the passwords off takes the same three things as turning them
    // on, a request from this computer and the administrator's own password,
    // and a refusal leaves them on: tried with a wrong password and with a
    // forwarded request carrying the right one, each refused as on the way
    // in, with the key's file as it was and the slots still there. Going on
    // past a refusal would let a session left open, or a reader on the
    // network, take away the protection the administrators chose.
    [Fact]
    public async Task TurningOff_NeedsThisComputer_AndTheirPassword()
    {
        await using StudioHost host = await StudioHost.StartAsync(proxies: TrustedProxies.Parse("127.0.0.1", out _), slotKeeper: new SlotKeeper(new PlainKeyKeeper()));
        HttpClient admin = await host.AdminAsync();
        Assert.Equal(HttpStatusCode.OK, (await TurnAsync(admin, "on", StudioHost.AdminPassword)).StatusCode);
        byte[] before = await File.ReadAllBytesAsync(host.Seal.KeyFile!, Ct);

        HttpResponseMessage wrong = await TurnAsync(admin, "off", "not the password");
        HttpResponseMessage forwarded = await StudioHost.PostAsync(admin, "/api/key-passwords/off", new { password = StudioHost.AdminPassword }, forwardedFor: "203.0.113.7", forwardedProto: "https");

        Assert.Equal(HttpStatusCode.Forbidden, wrong.StatusCode);
        Assert.Contains("access.wrongCredentials", await wrong.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, forwarded.StatusCode);
        Assert.Contains("keyPasswords.thisComputerOnly", await forwarded.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(before, await File.ReadAllBytesAsync(host.Seal.KeyFile!, Ct));
        Assert.True(KeySlots.Carries(before));
        Assert.True(host.Service<KeyPasswords>().On);
    }

    // Changing one's own password while the passwords are on writes a slot
    // only for an administrator who holds one: a person with another role
    // gets none, and the key's file stays as it was. Tried with an
    // integrator. A slot for every account that changes its password would
    // let anybody unlock the plant at the next restart.
    [Fact]
    public async Task OwnPasswordChange_OfSomebodyWithNoSlot_GivesNoSlot()
    {
        await using StudioHost host = await StudioHost.StartAsync(slotKeeper: new SlotKeeper(new PlainKeyKeeper()));
        HttpClient admin = await host.AdminAsync();
        const string Old = "Ivo's long enough secret";
        HttpClient integrator = await host.SignedInAsync("Ivo", Old, Role.Integrator);
        Assert.Equal(HttpStatusCode.OK, (await TurnAsync(admin, "on", StudioHost.AdminPassword)).StatusCode);
        byte[] before = await File.ReadAllBytesAsync(host.Seal.KeyFile!, Ct);

        HttpResponseMessage change = await StudioHost.PostAsync(integrator, "/api/access/password", new { current = Old, password = "a new long enough secret" });

        Assert.True(change.IsSuccessStatusCode, await change.Content.ReadAsStringAsync(Ct));
        byte[] after = await File.ReadAllBytesAsync(host.Seal.KeyFile!, Ct);
        Assert.Equal(1, KeySlots.Count(after));
        Assert.Null(CheapHashing.KeySlots.Open(after, "Ivo", new Secret("a new long enough secret")));
        Assert.Equal(before, after);
    }

    // Where whoever installs let the key's pages answer the network, the
    // passwords are turned on from there too, by the administrator with
    // their own password, and the view says so: the page that unlocks would
    // be reached from there, and a container's own computer is out of
    // everybody's reach.
    [Fact]
    public async Task WithTheKeysPagesOnTheNetwork_TurningOn_IsAllowedFromThere()
    {
        await using StudioHost host = await StudioHost.StartAsync(proxies: TrustedProxies.Parse("127.0.0.1", out _), slotKeeper: new SlotKeeper(new PlainKeyKeeper()), keyPagesOnNetwork: true);
        HttpClient admin = await host.AdminAsync();
        admin.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.7");
        admin.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");

        Assert.Contains("\"changeableHere\":true", await admin.GetStringAsync("/api/key-passwords", Ct), StringComparison.Ordinal);
        HttpResponseMessage wrong = await TurnAsync(admin, "on", "not the password");
        Assert.Contains("access.wrongCredentials", await wrong.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await TurnAsync(admin, "on", StudioHost.AdminPassword)).StatusCode);

        Assert.True(KeySlots.Carries(await File.ReadAllBytesAsync(host.Seal.KeyFile!, Ct)));
    }

    // Turning them off puts the key back under the system's protection, so
    // the next start needs nobody, makes the keeper forget the key it held,
    // and is recorded; changing one's own
    // password while they are on writes that administrator's slot anew, so
    // the next start takes the new password and not the old. Both need the
    // password; a slot left under an old password would leave the
    // administrator unable to unlock after a restart.
    [Fact]
    public async Task OwnPasswordChange_FollowsIntoTheSlot_AndTurningOffNeedsNobodyAgain()
    {
        var keeper = new SlotKeeper(new PlainKeyKeeper());
        await using StudioHost host = await StudioHost.StartAsync(slotKeeper: keeper);
        HttpClient admin = await host.AdminAsync();
        string keyFile = host.Seal.KeyFile!;
        const string Changed = "a new long enough secret";
        Assert.Equal(HttpStatusCode.OK, (await TurnAsync(admin, "on", StudioHost.AdminPassword)).StatusCode);

        HttpResponseMessage change = await StudioHost.PostAsync(admin, "/api/access/password", new { current = StudioHost.AdminPassword, password = Changed });
        Assert.True(change.IsSuccessStatusCode, await change.Content.ReadAsStringAsync(Ct));

        byte[] slots = await File.ReadAllBytesAsync(keyFile, Ct);
        Assert.Null(CheapHashing.KeySlots.Open(slots, StudioHost.AdminName, new Secret(StudioHost.AdminPassword)));
        Assert.NotNull(CheapHashing.KeySlots.Open(slots, StudioHost.AdminName, new Secret(Changed)));

        Assert.Equal(HttpStatusCode.OK, (await TurnAsync(admin, "off", Changed)).StatusCode);

        Assert.False(KeySlots.Carries(await File.ReadAllBytesAsync(keyFile, Ct)));
        Assert.Equal(DataKeyState.Usable, host.Seal.KeyState);
        Assert.Throws<DataKeyLockedException>(() => keeper.Unprotect(slots));
        Assert.Equal(AuditAction.KeyPasswordsOff, (await host.Audit.FindAsync(new AuditQuery(), Ct))[0].Action);
    }

    // Turning the passwords off while they are not on is refused as 409
    // keyPasswords.alreadyOff, with the right password typed and the key's file
    // as it was, and nothing is recorded: the request goes no further than the
    // refusal. Going on would rewrite the key's file and log a change that was
    // never made.
    [Fact]
    public async Task TurningOff_WhileTheyAreNotOn_IsRefused_AndChangesNothing()
    {
        await using StudioHost host = await StudioHost.StartAsync(slotKeeper: new SlotKeeper(new PlainKeyKeeper()));
        HttpClient admin = await host.AdminAsync();
        byte[] before = await File.ReadAllBytesAsync(host.Seal.KeyFile!, Ct);

        HttpResponseMessage refused = await TurnAsync(admin, "off", StudioHost.AdminPassword);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("keyPasswords.alreadyOff", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(before, await File.ReadAllBytesAsync(host.Seal.KeyFile!, Ct));
        Assert.DoesNotContain(await host.Audit.FindAsync(new AuditQuery(), Ct), entry => entry.Action == AuditAction.KeyPasswordsOff);
    }

    // Turning the passwords on while the key is already under them throws
    // InvalidOperationException and leaves the file with every administrator's
    // slot as it was: a first slot written in its place would drop the
    // others', and nobody else could unlock after a restart. The route checks
    // first, so only a turning on that comes between two others reaches it.
    [Fact]
    public async Task TurningOn_WhileAlreadyUnderPasswords_ThrowsAndKeepsTheSlots()
    {
        await using StudioHost host = await StudioHost.StartAsync(slotKeeper: new SlotKeeper(new PlainKeyKeeper()));
        HttpClient admin = await host.AdminAsync();
        Assert.Equal(HttpStatusCode.OK, (await TurnAsync(admin, "on", StudioHost.AdminPassword)).StatusCode);
        byte[] before = await File.ReadAllBytesAsync(host.Seal.KeyFile!, Ct);

        Assert.Throws<InvalidOperationException>(() => host.Service<KeyPasswords>().TurnOn("Other", new Secret("another long enough secret")));

        byte[] after = await File.ReadAllBytesAsync(host.Seal.KeyFile!, Ct);
        Assert.Equal(before, after);
        Assert.NotNull(CheapHashing.KeySlots.Open(after, StudioHost.AdminName, new Secret(StudioHost.AdminPassword)));
    }

    // A new password the accounts refuse (too short) leaves the slot opening
    // with the password of before: the password's rules are checked before
    // the slot is written. A slot left under a password the account never
    // took would leave the administrator unable to unlock after a restart.
    [Fact]
    public async Task ARefusedPasswordChange_LeavesTheSlotAsItWas()
    {
        await using StudioHost host = await StudioHost.StartAsync(slotKeeper: new SlotKeeper(new PlainKeyKeeper()));
        HttpClient admin = await host.AdminAsync();
        Assert.Equal(HttpStatusCode.OK, (await TurnAsync(admin, "on", StudioHost.AdminPassword)).StatusCode);

        HttpResponseMessage refused = await StudioHost.PostAsync(admin, "/api/access/password", new { current = StudioHost.AdminPassword, password = "short" });

        Assert.False(refused.IsSuccessStatusCode);
        byte[] slots = await File.ReadAllBytesAsync(host.Seal.KeyFile!, Ct);
        Assert.NotNull(CheapHashing.KeySlots.Open(slots, StudioHost.AdminName, new Secret(StudioHost.AdminPassword)));
        Assert.Null(CheapHashing.KeySlots.Open(slots, StudioHost.AdminName, new Secret("short")));
    }

    // A key file that cannot be read or written while one's own password
    // changes refuses the change with 503 and changes nothing: the old
    // password still signs in and still opens the slot. Tried with the file
    // held open by another program. A password changed while its slot
    // could not follow would leave the next start on the old one.
    [Fact]
    public async Task AKeyFileOutOfReach_LeavesThePasswordAsItWas()
    {
        await using StudioHost host = await StudioHost.StartAsync(slotKeeper: new SlotKeeper(new PlainKeyKeeper()));
        HttpClient admin = await host.AdminAsync();
        Assert.Equal(HttpStatusCode.OK, (await TurnAsync(admin, "on", StudioHost.AdminPassword)).StatusCode);

        HttpResponseMessage refused;
        using (new FileStream(host.Seal.KeyFile!, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            refused = await StudioHost.PostAsync(admin, "/api/access/password", new { current = StudioHost.AdminPassword, password = "a new long enough secret" });
        }

        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        Assert.Contains("keyPasswords.notChanged", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.NotNull(host.Users.SignIn(StudioHost.AdminName, StudioHost.AdminPassword));
        byte[] slots = await File.ReadAllBytesAsync(host.Seal.KeyFile!, Ct);
        Assert.NotNull(CheapHashing.KeySlots.Open(slots, StudioHost.AdminName, new Secret(StudioHost.AdminPassword)));
    }

    private static Task<HttpResponseMessage> TurnAsync(HttpClient client, string way, string password) =>
        StudioHost.PostAsync(client, $"/api/key-passwords/{way}", new { password });
}
