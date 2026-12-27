using System.Net;
using System.Runtime.Versioning;
using System.Text.Json;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Hosting;
using DataRelay.WebStudio.Tests.Access;
using DataRelay.WebStudio.Tests.Hosting;
using DataRelay.WebStudio.Unlock;
using Xunit;

namespace DataRelay.WebStudio.Tests.Unlock;

public sealed class AdministratorSlotsApiTest
{
    private const string Lucia = "Lucia";
    private const string LuciaPassword = "Lucia's long enough secret";
    private const string Changed = "a new long enough secret";

    private static readonly AuditActor By = new(StudioHost.AdminName, AuditActor.Session, "127.0.0.1");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // While the passwords are on, a sign-in gives an administrator who lacks
    // a slot one under the password just typed, and records it naming them;
    // an integrator gets none, a second sign-in writes nothing, and with the
    // passwords off an administrator's sign-in leaves the key's file as it
    // was. Without it, a second administrator could never unlock after a
    // restart; with a slot for every role, anybody signed in once could.
    [Fact]
    public async Task ASignIn_GivesAnAdministratorTheirSlot_AndNobodyElse()
    {
        await using StudioHost host = await StudioHost.StartAsync(slotKeeper: new SlotKeeper(new PlainKeyKeeper()));
        HttpClient admin = await host.AdminAsync();
        await host.SignedInAsync(Lucia, LuciaPassword, Role.Administrator);
        Assert.False(KeySlots.Carries(await KeyFileAsync(host)));
        await TurnOnAsync(admin);

        await SignInAsync(host, Lucia, LuciaPassword);
        await host.SignedInAsync("Ivo", "Ivo's long enough secret", Role.Integrator);

        byte[] slots = await KeyFileAsync(host);
        Assert.Equal(Lucia, CheapHashing.KeySlots.Open(slots, Lucia, new Secret(LuciaPassword))?.Name);
        Assert.Null(CheapHashing.KeySlots.Open(slots, "Ivo", new Secret("Ivo's long enough secret")));
        Assert.Equal(2, KeySlots.Count(slots));
        Assert.Contains(await host.Audit.FindAsync(new AuditQuery(), Ct), entry => entry.Action == AuditAction.KeySlotGiven && entry.Target == Lucia);

        await SignInAsync(host, Lucia, LuciaPassword);
        Assert.Equal(slots, await KeyFileAsync(host));
    }

    // A password set by somebody else, the administrator's role taken away
    // and the account removed each take that person's slot away, recorded
    // naming them; after a password set by somebody else, the next sign-in
    // gives the slot back under the new password. A slot left behind would
    // let an old password, or a person no longer an administrator, unlock
    // the plant.
    [Fact]
    public async Task ChangesBySomebodyElse_TakeTheSlotAway()
    {
        await using StudioHost host = await StudioHost.StartAsync(slotKeeper: new SlotKeeper(new PlainKeyKeeper()));
        HttpClient admin = await host.AdminAsync();
        await host.SignedInAsync(Lucia, LuciaPassword, Role.Administrator);
        await TurnOnAsync(admin);
        await SignInAsync(host, Lucia, LuciaPassword);

        Assert.Equal(HttpStatusCode.OK, (await StudioHost.PostAsync(admin, $"/api/users/{Lucia}/password", new { password = Changed })).StatusCode);
        Assert.Null(CheapHashing.KeySlots.Open(await KeyFileAsync(host), Lucia, new Secret(LuciaPassword)));
        Assert.Equal(AuditAction.KeySlotTakenAway, (await host.Audit.FindAsync(new AuditQuery(), Ct))[1].Action);
        await SignInAsync(host, Lucia, Changed);
        Assert.NotNull(CheapHashing.KeySlots.Open(await KeyFileAsync(host), Lucia, new Secret(Changed)));

        Assert.Equal(HttpStatusCode.OK, (await SendAsync(admin, HttpMethod.Put, $"/api/users/{Lucia}/access", new { role = "Integrator" })).StatusCode);
        Assert.Equal(1, KeySlots.Count(await KeyFileAsync(host)));

        await host.Users.RemoveAsync(Lucia, By, Ct);
        await host.Users.AddAsync(Lucia, Changed, Role.Administrator, [], By, Ct);
        await SignInAsync(host, Lucia, Changed);
        Assert.Equal(2, KeySlots.Count(await KeyFileAsync(host)));
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(admin, HttpMethod.Delete, $"/api/users/{Lucia}")).StatusCode);
        Assert.Equal(1, KeySlots.Count(await KeyFileAsync(host)));
        Assert.NotNull(CheapHashing.KeySlots.Open(await KeyFileAsync(host), StudioHost.AdminName, new Secret(StudioHost.AdminPassword)));
    }

    // The last slot is never taken away: its holder's password set by another
    // owner, their role lowered below the administrator and their account
    // removed are each refused with 409 keyPasswords.lastSlot, and the
    // account and the key's file stay as they were. Taking it would leave a
    // key that opens for nobody, and the plant stopped for good at the next
    // restart.
    [Fact]
    public async Task TheLastSlot_IsNeverTakenAway()
    {
        await using StudioHost host = await StudioHost.StartAsync(slotKeeper: new SlotKeeper(new PlainKeyKeeper()));
        HttpClient admin = await host.AdminAsync();
        HttpClient lucia = await host.SignedInAsync(Lucia, LuciaPassword, Role.Owner);
        await TurnOnAsync(admin);
        byte[] before = await KeyFileAsync(host);
        string holder = StudioHost.AdminName;

        HttpResponseMessage[] refused =
        [
            await StudioHost.PostAsync(lucia, $"/api/users/{holder}/password", new { password = Changed }),
            await SendAsync(lucia, HttpMethod.Put, $"/api/users/{holder}/access", new { role = "Integrator" }),
            await SendAsync(lucia, HttpMethod.Delete, $"/api/users/{holder}")
        ];

        foreach (HttpResponseMessage response in refused)
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Contains("keyPasswords.lastSlot", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        Assert.Equal(before, await KeyFileAsync(host));
        UserAccount? still = host.Users.SignIn(holder, StudioHost.AdminPassword);
        Assert.NotNull(still);
        Assert.Equal(Role.Owner, still.Role);
    }

    // One's own password is never set from the users' page, with the
    // passwords on or off and whatever the case of the name: refused with
    // 409 users.ownPasswordFromMenu, the password and the key's file as they
    // were. It is changed from one's own menu, with the current one typed;
    // otherwise a session left open could choose the password that signs in
    // and the one that unlocks the plant.
    [Fact]
    public async Task OnesOwnPassword_IsNotSetFromTheUsersPage()
    {
        await using StudioHost host = await StudioHost.StartAsync(slotKeeper: new SlotKeeper(new PlainKeyKeeper()));
        HttpClient admin = await host.AdminAsync();
        string path = $"/api/users/{StudioHost.AdminName.ToUpperInvariant()}/password";

        HttpResponseMessage off = await StudioHost.PostAsync(admin, path, new { password = Changed });
        await TurnOnAsync(admin);
        byte[] before = await KeyFileAsync(host);
        HttpResponseMessage on = await StudioHost.PostAsync(admin, path, new { password = Changed });

        foreach (HttpResponseMessage response in new[] { off, on })
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Contains("users.ownPasswordFromMenu", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        Assert.Equal(before, await KeyFileAsync(host));
        Assert.NotNull(host.Users.SignIn(StudioHost.AdminName, StudioHost.AdminPassword));
    }

    // Putting the key's file back after a failed change happens only while
    // the file is still the one that change wrote: after a later change,
    // undoing the first leaves the later one in place. Otherwise a slot
    // given or taken away meanwhile would be silently lost.
    [Fact]
    public async Task UndoingAChange_KeepsALaterOne()
    {
        await using StudioHost host = await StudioHost.StartAsync(slotKeeper: new SlotKeeper(new PlainKeyKeeper()));
        HttpClient admin = await host.AdminAsync();
        await TurnOnAsync(admin);
        KeyPasswords passwords = host.Service<KeyPasswords>();
        passwords.Give(Lucia, new Secret(LuciaPassword), [StudioHost.AdminName, Lucia]);
        passwords.Give("Lino", new Secret("Lino's long enough secret"), [StudioHost.AdminName, Lucia, "Lino"]);

        KeyFileChange first = passwords.TakeAway(Lucia);
        passwords.TakeAway("Lino");
        byte[] later = await KeyFileAsync(host);
        passwords.Undo(first);

        Assert.Equal(later, await KeyFileAsync(host));
        Assert.Equal(1, KeySlots.Count(later));
    }

    // A sign-in puts right slots that no longer follow the accounts, as a
    // restore of older ones leaves them when none would still hold: the one
    // under a password the account no longer has is written under the one just
    // typed, and those of nobody who may hold one go. Risk: a plant that no
    // password of today unlocks at the next restart, though the page says that
    // its administrator can, or that somebody removed still does.
    [Fact]
    public async Task ASignIn_PutsRightTheSlotsARestoreLeft()
    {
        await using StudioHost host = await StudioHost.StartAsync(slotKeeper: new SlotKeeper(new PlainKeyKeeper()));
        await TwoSlotsAsync(host);
        await host.Users.SetOwnPasswordAsync(host.Users.Find(StudioHost.AdminName)!, Changed, By, Ct);
        await host.Users.RemoveAsync(Lucia, By, Ct);
        Assert.Equal(2, KeySlots.Count(await KeyFileAsync(host)));

        await SignInAsync(host, StudioHost.AdminName, Changed);

        byte[] slots = await KeyFileAsync(host);
        Assert.Equal(1, KeySlots.Count(slots));
        Assert.NotNull(CheapHashing.KeySlots.Open(slots, StudioHost.AdminName, new Secret(Changed)));
        await SignInAsync(host, StudioHost.AdminName, Changed);
        Assert.Equal(slots, await KeyFileAsync(host));
    }

    // A change that took a slot away and is then refused by the accounts puts
    // the slot back as it was: tried with a role change to no role at all. A
    // removal of a name no account has takes no slot. A refused change that
    // still took the slot would leave an administrator unable to unlock for
    // nothing.
    [Fact]
    public async Task ARefusedChange_LeavesTheSlot()
    {
        await using StudioHost host = await StudioHost.StartAsync(slotKeeper: new SlotKeeper(new PlainKeyKeeper()));
        HttpClient admin = await TwoSlotsAsync(host);
        byte[] before = await KeyFileAsync(host);

        HttpResponseMessage noRole = await SendAsync(admin, HttpMethod.Put, $"/api/users/{Lucia}/access", new { });
        HttpResponseMessage nobody = await SendAsync(admin, HttpMethod.Delete, $"/api/users/{Lucia}x");

        Assert.False(noRole.IsSuccessStatusCode);
        Assert.False(nobody.IsSuccessStatusCode);
        Assert.Equal(before, await KeyFileAsync(host));
        Assert.NotNull(CheapHashing.KeySlots.Open(before, Lucia, new Secret(LuciaPassword)));
    }

    // A name written another way finds the account and its slot alike: a
    // removal with a trailing space takes both. An account gone whose slot
    // stayed would go on opening the data key.
    [Fact]
    public async Task ARemovalByANameWrittenAnotherWay_TakesTheSlotToo()
    {
        await using StudioHost host = await StudioHost.StartAsync(slotKeeper: new SlotKeeper(new PlainKeyKeeper()));
        HttpClient admin = await TwoSlotsAsync(host);

        HttpResponseMessage spaced = await SendAsync(admin, HttpMethod.Delete, $"/api/users/{Lucia}%20");

        Assert.True(spaced.IsSuccessStatusCode);
        Assert.Null(host.Users.Find(Lucia));
        Assert.Null(CheapHashing.KeySlots.Open(await KeyFileAsync(host), Lucia, new Secret(LuciaPassword)));
    }

    // A change to somebody the person does not manage is refused before the
    // slot is touched: an administrator who sets an owner's password, takes
    // their role away or removes them leaves the key's file as it was, and no
    // entry of a slot taken away. Risk: a slot taken away first and put back
    // after the refusal is lost if DataRelay stops in between, so an
    // administrator could cost an owner the way to unlock the plant.
    [Fact]
    public async Task AChangeToSomebodyNotManaged_NeverTouchesTheirSlot()
    {
        await using StudioHost host = await StudioHost.StartAsync(slotKeeper: new SlotKeeper(new PlainKeyKeeper()));
        await TwoSlotsAsync(host);
        HttpClient marta = await host.SignedInAsync("Marta", "Marta's long enough secret", Role.Administrator);
        byte[] before = await KeyFileAsync(host);
        string owner = $"/api/users/{StudioHost.AdminName}";

        HttpResponseMessage[] refused =
        [
            await StudioHost.PostAsync(marta, $"{owner}/password", new { password = Changed }),
            await SendAsync(marta, HttpMethod.Put, $"{owner}/access", new { role = "Integrator" }),
            await SendAsync(marta, HttpMethod.Delete, owner)
        ];

        Assert.All(refused, response => Assert.False(response.IsSuccessStatusCode));
        Assert.Equal(before, await KeyFileAsync(host));
        Assert.DoesNotContain(await host.Audit.FindAsync(new AuditQuery(), Ct), entry => entry.Action is AuditAction.KeySlotTakenAway or AuditAction.ChangeFailed);
    }

    // A change that answers with a refusal instead of throwing puts the key's
    // file back as well: around a slot taken away, where the log then says
    // that change failed, referring to the slot's entry, and around one's
    // own password rewritten. A refusal that kept the change to the slot
    // would leave an administrator unable to unlock, or unlocking under a
    // password the account never took.
    [Fact]
    public async Task ARefusalAnswered_LeavesTheSlot()
    {
        await using StudioHost host = await StudioHost.StartAsync(slotKeeper: new SlotKeeper(new PlainKeyKeeper()));
        HttpClient admin = await TwoSlotsAsync(host);
        AdministratorSlots slots = host.Service<AdministratorSlots>();
        byte[] before = await KeyFileAsync(host);
        static Task<Reply> Refused() => Task.FromResult(Reply.No(new Refusal("test.refused", "Refused by the test."), (int)HttpStatusCode.Conflict));

        Reply takenAway = await slots.TakeAwayAroundAsync(Lucia, By, Refused, Ct);
        IReadOnlyList<AuditEntry> log = await host.Audit.FindAsync(new AuditQuery(), Ct);
        Reply rewritten = await slots.RewriteAroundAsync(Lucia, new Secret(Changed), Refused, Ct);

        Assert.Equal(((int)HttpStatusCode.Conflict, "test.refused"), (takenAway.Status, takenAway.Refusal?.Code));
        Assert.Equal(((int)HttpStatusCode.Conflict, "test.refused"), (rewritten.Status, rewritten.Refusal?.Code));
        Assert.Equal(AuditAction.ChangeFailed, log[0].Action);
        Assert.Equal((AuditAction.KeySlotTakenAway, log[1].Sequence), (log[1].Action, log[0].Refers));
        Assert.Equal(before, await KeyFileAsync(host));
    }

    // A sign-in gives a slot only to the account as it still is: one read
    // before its password was set by somebody else, before its administrator's
    // role was taken away, or before it was removed, gives none. Without it,
    // a sign-in crossing such a change would leave a slot under the old
    // password, or for somebody no longer an administrator.
    [Fact]
    public async Task ASignInReadBeforeAChange_GivesNoSlot()
    {
        await using StudioHost host = await StudioHost.StartAsync(slotKeeper: new SlotKeeper(new PlainKeyKeeper()));
        HttpClient admin = await host.AdminAsync();
        await TurnOnAsync(admin);
        AdministratorSlots slots = host.Service<AdministratorSlots>();
        byte[] before = await KeyFileAsync(host);

        UserAccount stale = await host.Users.AddAsync(Lucia, LuciaPassword, Role.Administrator, [], By, Ct);
        await host.Users.SetPasswordAsync(Lucia, Changed, By, Ct);
        await slots.GiveAtSignInAsync(stale, new Secret(LuciaPassword), By, Ct);

        UserAccount demoted = await host.Users.AddAsync("Lino", "Lino's long enough secret", Role.Administrator, [], By, Ct);
        await host.Users.SetAccessAsync("Lino", Role.Integrator, [], By, Ct);
        await slots.GiveAtSignInAsync(demoted, new Secret("Lino's long enough secret"), By, Ct);

        UserAccount removed = await host.Users.AddAsync("Lia", "Lia's long enough secret", Role.Administrator, [], By, Ct);
        await host.Users.RemoveAsync("Lia", By, Ct);
        await slots.GiveAtSignInAsync(removed, new Secret("Lia's long enough secret"), By, Ct);

        Assert.Equal(before, await KeyFileAsync(host));
    }

    // A key's file that cannot be read or written refuses a change that
    // would take a slot away with 503 keyPasswords.notChanged and leaves the
    // account and its slot. Tried with the file held open by another
    // program. A file that cannot be read may hold the slot all the same, and
    // a removal going on without it would leave the slot behind.
    [Fact]
    public async Task AKeyFileOutOfReach_RefusesTheRemoval_AndLeavesTheAccount()
    {
        await using StudioHost host = await StudioHost.StartAsync(slotKeeper: new SlotKeeper(new PlainKeyKeeper()));
        HttpClient admin = await TwoSlotsAsync(host);

        HttpResponseMessage removal;
        using (new FileStream(host.Seal.KeyFile!, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            removal = await SendAsync(admin, HttpMethod.Delete, $"/api/users/{Lucia}");
        }

        Assert.Equal(HttpStatusCode.ServiceUnavailable, removal.StatusCode);
        Assert.Contains("keyPasswords.notChanged", await removal.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.NotNull(host.Users.Find(Lucia));
        Assert.NotNull(CheapHashing.KeySlots.Open(await KeyFileAsync(host), Lucia, new Secret(LuciaPassword)));
    }

    // A key's file that can be read but not written refuses a removal that
    // would take a slot away, with 503 keyPasswords.notChanged, and leaves the
    // account and its slot: tried on Windows with the file open to readers and
    // to nobody who writes, elsewhere, where an open file can be replaced, with
    // its folder closed to new files. The refusal comes after the slot was
    // found, so it is the failed writing, not the reading, that is answered.
    // Going on would remove the account and leave its slot behind, under a
    // password nobody holds.
    [Fact]
    public async Task AKeyFileThatCannotBeWritten_RefusesTheRemoval_AndLeavesTheAccount()
    {
        Assert.SkipWhen(!OperatingSystem.IsWindows() && Environment.IsPrivilegedProcess, "File modes do not keep root out.");
        await using StudioHost host = await StudioHost.StartAsync(slotKeeper: new SlotKeeper(new PlainKeyKeeper()));
        HttpClient admin = await TwoSlotsAsync(host);
        byte[] before = await KeyFileAsync(host);

        HttpResponseMessage removal;
        using (NotWritable(host.Seal.KeyFile!))
        {
            removal = await SendAsync(admin, HttpMethod.Delete, $"/api/users/{Lucia}");
        }

        Assert.Equal(HttpStatusCode.ServiceUnavailable, removal.StatusCode);
        Assert.Contains("keyPasswords.notChanged", await removal.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.NotNull(host.Users.Find(Lucia));
        Assert.Equal(before, await KeyFileAsync(host));
    }

    // A change that fails after the slot was taken away, by a fault of the
    // key's file or of anything else, puts the slot back and lets the failure
    // go on as it is, instead of answering that the key could not be kept
    // anew: the key's file was changed and changed back, and saying otherwise
    // would hide a fault of the change itself behind one of the key.
    [Fact]
    public async Task AChangeThatFailsAfterTheSlotWentAway_PutsItBack_AndTheFailureGoesOn()
    {
        await using StudioHost host = await StudioHost.StartAsync(slotKeeper: new SlotKeeper(new PlainKeyKeeper()));
        await TwoSlotsAsync(host);
        AdministratorSlots slots = host.Service<AdministratorSlots>();
        byte[] before = await KeyFileAsync(host);

        await Assert.ThrowsAsync<IOException>(() => slots.TakeAwayAroundAsync(Lucia, By, () => throw new IOException("The change failed."), Ct));

        Assert.Equal(before, await KeyFileAsync(host));
    }

    // Turning the passwords on at the first start answers false, and leaves the
    // key's file as it was, when the key is under passwords already: the first
    // account's choice cannot be kept, and the account stays. A first slot
    // written over the others would leave nobody able to unlock.
    [Fact]
    public async Task TurningOnAtTheFirstStart_WhileOn_AnswersFalse_AndKeepsTheFile()
    {
        await using StudioHost host = await StudioHost.StartAsync(slotKeeper: new SlotKeeper(new PlainKeyKeeper()));
        HttpClient admin = await host.AdminAsync();
        await TurnOnAsync(admin);
        byte[] before = await KeyFileAsync(host);

        bool kept = await host.Service<AdministratorSlots>().TurnOnAtFirstStartAsync(host.Users.Find(StudioHost.AdminName)!, new Secret(StudioHost.AdminPassword), By, Ct);

        Assert.False(kept);
        Assert.Equal(before, await KeyFileAsync(host));
    }

    // The passwords are turned on only by the account as it was when its
    // password was checked: once it has another password, nothing is
    // written and the log holds no change. A first slot under the old password
    // would unlock the plant for whoever the new one shuts out.
    [Fact]
    public async Task TurningOn_AfterThePasswordChanged_WritesNothing()
    {
        await using StudioHost host = await StudioHost.StartAsync(slotKeeper: new SlotKeeper(new PlainKeyKeeper()));
        await host.AdminAsync();
        UserAccount verified = host.Users.Find(StudioHost.AdminName)!;
        await host.Users.SetOwnPasswordAsync(verified, "another long password", By, Ct);
        byte[] before = await KeyFileAsync(host);

        bool turnedOn = await host.Service<AdministratorSlots>().TryTurnOnAsync(verified, new Secret(StudioHost.AdminPassword), By, Ct);

        Assert.False(turnedOn);
        Assert.Equal(before, await KeyFileAsync(host));
        Assert.Empty(await host.Audit.FindAsync(new AuditQuery(Action: AuditAction.KeyPasswordsOn), Ct));
    }

    // The passwords are turned off only for the account as it was when its
    // password was checked: once it has another password they stay on and the
    // log holds no change. Whoever the new one shuts out would otherwise have
    // the plant start with nobody unlocking it.
    [Fact]
    public async Task TurningOff_AfterThePasswordChanged_WritesNothing()
    {
        await using StudioHost host = await StudioHost.StartAsync(slotKeeper: new SlotKeeper(new PlainKeyKeeper()));
        HttpClient admin = await host.AdminAsync();
        await TurnOnAsync(admin);
        UserAccount verified = host.Users.Find(StudioHost.AdminName)!;
        await host.Users.SetOwnPasswordAsync(verified, "another long password", By, Ct);
        byte[] before = await KeyFileAsync(host);

        bool turnedOff = await host.Service<AdministratorSlots>().TryTurnOffAsync(verified, By, Ct);

        Assert.False(turnedOff);
        Assert.Equal(before, await KeyFileAsync(host));
        Assert.Empty(await host.Audit.FindAsync(new AuditQuery(Action: AuditAction.KeyPasswordsOff), Ct));
    }

    // A rewrite of one's own slot lets go of its turn when it is done: a
    // second one, asked after the first, is done too. A turn kept would leave
    // every sign-in, removal and password change waiting for good.
    [Fact]
    public async Task ARewrite_LetsGoOfItsTurn()
    {
        await using StudioHost host = await StudioHost.StartAsync(slotKeeper: new SlotKeeper(new PlainKeyKeeper()));
        HttpClient admin = await host.AdminAsync();
        await TurnOnAsync(admin);
        AdministratorSlots slots = host.Service<AdministratorSlots>();
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        wait.CancelAfter(TimeSpan.FromSeconds(10));

        Reply first = await slots.RewriteAroundAsync(StudioHost.AdminName, new Secret(StudioHost.AdminPassword), () => Task.FromResult(Reply.NoContent), wait.Token);
        Reply second = await slots.RewriteAroundAsync(StudioHost.AdminName, new Secret(StudioHost.AdminPassword), () => Task.FromResult(Reply.NoContent), wait.Token);

        Assert.False(first.Failed);
        Assert.False(second.Failed);
    }

    // The users' page says, for each person, whether their password unlocks
    // the key while the passwords are on: true for the administrator who
    // turned them on, false for one who has not signed in since and gets a
    // slot then, and nothing for a person who is no administrator, nor for a
    // service, nor for anybody while the passwords are off. Without it,
    // nobody can tell who could start the plant after a restart; with false
    // for a person who never gets a slot, the page and the terminal would
    // each have to tell for themselves who does.
    [Fact]
    public async Task TheUsersPage_SaysWhoHoldsASlot_WhileThePasswordsAreOn()
    {
        await using StudioHost host = await StudioHost.StartAsync(slotKeeper: new SlotKeeper(new PlainKeyKeeper()));
        HttpClient admin = await host.AdminAsync();
        await host.Users.AddAsync(Lucia, LuciaPassword, Role.Administrator, [], By, Ct);
        await host.Users.AddServiceAsync("Scada", Role.Observer, [], By, Ct);
        await host.Users.AddAsync("Marco", LuciaPassword, Role.Operator, [], By, Ct);

        Dictionary<string, JsonElement> off = await UsersAsync(admin);
        Assert.All(off.Values, user => Assert.Equal(JsonValueKind.Null, user.GetProperty("keySlot").ValueKind));

        await TurnOnAsync(admin);
        Dictionary<string, JsonElement> on = await UsersAsync(admin);

        Assert.True(on[StudioHost.AdminName].GetProperty("keySlot").GetBoolean());
        Assert.False(on[Lucia].GetProperty("keySlot").GetBoolean());
        Assert.Equal(JsonValueKind.Null, on["Scada"].GetProperty("keySlot").ValueKind);
        Assert.Equal(JsonValueKind.Null, on["Marco"].GetProperty("keySlot").ValueKind);
    }

    // While the passwords are on and the key's file cannot be read, the users'
    // page still answers 200 and says nothing about slots for anybody: a null
    // keySlot, as with the passwords off. Tried with the file held open by
    // another program. A failed read must not take the whole list down, and
    // must not claim that nobody holds a slot.
    [Fact]
    public async Task AKeyFileOutOfReach_LeavesTheUsersPage_SayingNothingAboutSlots()
    {
        await using StudioHost host = await StudioHost.StartAsync(slotKeeper: new SlotKeeper(new PlainKeyKeeper()));
        HttpClient admin = await host.AdminAsync();
        await TurnOnAsync(admin);

        HttpResponseMessage response;
        using (new FileStream(host.Seal.KeyFile!, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            response = await admin.GetAsync("/api/users", Ct);
        }

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement[] users = (await response.Content.ReadFromJsonAsync<JsonElement[]>(Ct))!;
        Assert.NotEmpty(users);
        Assert.All(users, user => Assert.Equal(JsonValueKind.Null, user.GetProperty("keySlot").ValueKind));
    }

    // The answer to a person added, or to a role set, says whether that
    // person's password unlocks the key, as the list would right after: also
    // when setting the role took the slot away, which leaves a person below
    // the administrator nothing to say. A service's says nothing. Answering
    // nothing, the page would show a changed account as if the passwords were
    // off.
    [Fact]
    public async Task AChangesAnswer_SaysWhetherThePersonHoldsASlot()
    {
        await using StudioHost host = await StudioHost.StartAsync(slotKeeper: new SlotKeeper(new PlainKeyKeeper()));
        HttpClient admin = await host.AdminAsync();
        await TurnOnAsync(admin);

        JsonElement added = await AnswerAsync(await StudioHost.PostAsync(admin, "/api/users", new { name = Lucia, password = LuciaPassword, role = "Administrator" }));
        JsonElement service = await AnswerAsync(await StudioHost.PostAsync(admin, "/api/users/services", new { name = "Scada" }));
        await SignInAsync(host, Lucia, LuciaPassword);
        JsonElement kept = await AnswerAsync(await SendAsync(admin, HttpMethod.Put, $"/api/users/{Lucia}/access", new { role = "Administrator" }));
        JsonElement demoted = await AnswerAsync(await SendAsync(admin, HttpMethod.Put, $"/api/users/{Lucia}/access", new { role = "Integrator" }));

        Assert.False(added.GetProperty("keySlot").GetBoolean());
        Assert.Equal(JsonValueKind.Null, service.GetProperty("keySlot").ValueKind);
        Assert.True(kept.GetProperty("keySlot").GetBoolean());
        Assert.Equal(JsonValueKind.Null, demoted.GetProperty("keySlot").ValueKind);
    }

    // The first account can turn the passwords on as it is made, from this
    // computer only: the page is told it is offered from here and not to a
    // request a trusted proxy carried from the network, which is refused
    // with 403 keyPasswords.thisComputerOnly and makes no account; from this
    // computer the answer says so, the key's file holds the first account's
    // slot, the log records it naming them, and it is offered no more.
    // Offered to the network, a password would be chosen where it can never
    // unlock.
    [Fact]
    public async Task TheFirstAccount_CanTurnThePasswordsOn_FromThisComputerOnly()
    {
        await using StudioHost host = await StudioHost.StartAsync(proxies: TrustedProxies.Parse("127.0.0.1", out _), slotKeeper: new SlotKeeper(new PlainKeyKeeper()));
        var body = new { name = StudioHost.AdminName, password = StudioHost.AdminPassword, keyPasswords = true };
        Assert.True(await OfferedAsync(host, forwardedFor: null));
        Assert.False(await OfferedAsync(host, forwardedFor: "203.0.113.7"));

        HttpResponseMessage forwarded = await StudioHost.PostAsync(host.NewClient(), "/api/access/setup", body, forwardedFor: "203.0.113.7", forwardedProto: "https");
        Assert.Equal(HttpStatusCode.Forbidden, forwarded.StatusCode);
        Assert.Contains("keyPasswords.thisComputerOnly", await forwarded.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Empty(host.Users.All);

        HttpResponseMessage local = await StudioHost.PostAsync(host.NewClient(), "/api/access/setup", body);

        Assert.Equal(HttpStatusCode.OK, local.StatusCode);
        Assert.True((await local.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("keyPasswords").GetBoolean());
        Assert.NotNull(CheapHashing.KeySlots.Open(await KeyFileAsync(host), StudioHost.AdminName, new Secret(StudioHost.AdminPassword)));
        AuditEntry entry = (await host.Audit.FindAsync(new AuditQuery(), Ct))[0];
        Assert.Equal(AuditAction.KeyPasswordsOn, entry.Action);
        Assert.Equal(StudioHost.AdminName, entry.Target);
        Assert.False(await OfferedAsync(host, forwardedFor: null));
    }

    private static async Task<bool> OfferedAsync(StudioHost host, string? forwardedFor)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/access");
        StudioHost.Forward(request, forwardedFor, forwardedFor is null ? null : "https");
        HttpResponseMessage response = await host.NewClient().SendAsync(request, Ct);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("keyPasswordsOffered").GetBoolean();
    }

    // The first administrator turns the passwords on, and Lucia, an
    // administrator too, signs in once: two slots, so neither is the last.
    private static async Task<HttpClient> TwoSlotsAsync(StudioHost host)
    {
        HttpClient admin = await host.AdminAsync();
        await TurnOnAsync(admin);
        await host.SignedInAsync(Lucia, LuciaPassword, Role.Administrator);
        return admin;
    }

    private static Task<byte[]> KeyFileAsync(StudioHost host) => File.ReadAllBytesAsync(host.Seal.KeyFile!, Ct);

    private static async Task TurnOnAsync(HttpClient admin)
    {
        HttpResponseMessage response = await StudioHost.PostAsync(admin, "/api/key-passwords/on", new { password = StudioHost.AdminPassword });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
    }

    private static async Task SignInAsync(StudioHost host, string name, string password)
    {
        HttpResponseMessage response = await StudioHost.PostAsync(host.NewClient(), "/api/access/sign-in", new { name, password });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
    }

    private static async Task<Dictionary<string, JsonElement>> UsersAsync(HttpClient admin)
    {
        JsonElement[] users = (await admin.GetFromJsonAsync<JsonElement[]>("/api/users", Ct))!;
        return users.ToDictionary(user => user.GetProperty("name").GetString()!);
    }

    private static async Task<JsonElement> AnswerAsync(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body) };
        return await client.SendAsync(request, Ct);
    }

    // The file can be read but not replaced until what is given is disposed.
    private static IDisposable NotWritable(string file)
    {
        if (OperatingSystem.IsWindows())
        {
            return new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        }

        return new ReadOnlyFolder(Path.GetDirectoryName(file)!);
    }

    [UnsupportedOSPlatform("windows")]
    private sealed class ReadOnlyFolder : IDisposable
    {
        private readonly string _folder;
        private readonly UnixFileMode _mode;

        public ReadOnlyFolder(string folder)
        {
            _folder = folder;
            _mode = File.GetUnixFileMode(folder);
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        }

        public void Dispose() => File.SetUnixFileMode(_folder, _mode);
    }
}
