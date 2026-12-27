using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DataRelay.Engine.Hosting;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Snapshot;
using DataRelay.WebStudio.Stations;
using DataRelay.WebStudio.Tests.Access;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

// The snapshot as the studio offers it, against the product as it runs.
public sealed class SnapshotApiTest : SignedInAdministrator
{
    private const string Password = "Forno linea 3: pressa ferma!";
    private const string CredentialValue = "Server=x;Password=UnaPasswordRiconoscibile";

    private DataSeal Seal => Host.Service<EngineStartup>().Seal;

    private SealedSecrets Credentials => new(Host.Secrets, Seal);

    private static async Task<JsonElement> StatusAsync(HttpClient client) =>
        await client.GetFromJsonAsync<JsonElement>("/api/snapshot", Ct);

    private static async Task<byte[]> ExportAsync(HttpClient client, string? password = null)
    {
        HttpResponseMessage response = await StudioHost.PostAsync(client, "/api/snapshot/export", new { password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsByteArrayAsync(Ct);
    }

    private static Task<HttpResponseMessage> ImportAsync(HttpClient client, byte[] file, string? password = null) =>
        StudioHost.PostAsync(client, "/api/snapshot/import", new { file = Convert.ToBase64String(file), password });

    private static async Task<string> CodeOfAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString()!;

    private Task<RestoreOutcome> RestartAsync() =>
        SnapshotRestore.ApplyPendingAsync(new SnapshotPlace(Host.Data, Host.Stations, Host.Protocols, Seal), () => new AuditLog(Path.Combine(Host.Data, "audit-after"), Seal, TimeProvider.System), new RestoredSlots(On: false, _ => () => { }), TimeProvider.System, Ct);

    // Taking a snapshot goes from the maintainer up, and to an operator given
    // it; restoring one, or discarding one brought, from the administrator
    // up. The observer, the operator and the auditor reach none of it, and
    // nobody without a session gets in. Restoring a snapshot replaces every
    // account and credential, so it is worth what managing users is; taking
    // one only writes what the data key already seals.
    [Fact]
    public async Task TakingASnapshot_GoesFromTheMaintainerUp_RestoringFromTheAdministratorUp()
    {
        Role[] others = [Role.Observer, Role.Operator, Role.Auditor];
        foreach (Role role in others)
        {
            HttpClient refused = await Host.SignedInAsync(role.ToString(), AccountPassword, role);
            Assert.Equal(HttpStatusCode.Forbidden, (await refused.GetAsync("/api/snapshot", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await StudioHost.PostAsync(refused, "/api/snapshot/export", new { })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await ImportAsync(refused, [1])).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await StudioHost.PostAsync(refused, "/api/snapshot/cancel")).StatusCode);
        }

        HttpClient nobody = Host.NewClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await nobody.GetAsync("/api/snapshot", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await StudioHost.PostAsync(nobody, "/api/snapshot/export", new { })).StatusCode);

        HttpClient maintainer = await Host.SignedInAsync(Role.Maintainer.ToString(), AccountPassword, Role.Maintainer);
        HttpClient operatorGiven = await Host.SignedInAsync("Operator given it", AccountPassword, Role.Operator, Grant.TakeSnapshots);
        foreach (HttpClient taker in new[] { maintainer, operatorGiven })
        {
            Assert.Equal(HttpStatusCode.OK, (await taker.GetAsync("/api/snapshot", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await ImportAsync(taker, [1])).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await StudioHost.PostAsync(taker, "/api/snapshot/cancel")).StatusCode);
        }

        Assert.Equal(HttpStatusCode.OK, (await Admin.GetAsync("/api/snapshot", Ct)).StatusCode);
    }

    // Every change asks for the studio's own header, so another site's page in the
    // same browser cannot trigger one with the session's cookie: tried on export,
    // import and cancel.
    [Fact]
    public async Task EveryChange_AsksForTheStudiosHeader()
    {
        foreach (string path in new[] { "/api/snapshot/export", "/api/snapshot/import", "/api/snapshot/cancel" })
        {
            HttpResponseMessage response = await Host.ForeignPageOf(Admin).PostAsJsonAsync(path, new { password = Password }, Ct);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
    }

    // The product's password layer is written at exactly 600 000 iterations: a
    // reader at 599 999 cannot open it and one at the full cost can. The other
    // tests here run at a lower cost; if that leaked into the product, a stolen
    // snapshot with its key would be that much faster to break.
    [Fact]
    public async Task TheProductsFile_IsWrittenAtTheFullCost()
    {
        await using StudioHost host = await StudioHost.StartAsync(fullSnapshotCost: true);
        HttpClient admin = await host.SignedInAsync(AdminName, AccountPassword, Role.Administrator);

        byte[] file = await ExportAsync(admin, Password);

        Assert.Throws<PasswordFileException>(() => PasswordFile.AtCost(SnapshotFile.PasswordHeader, 599_999).Read(file, new Secret(Password)));
        Assert.NotEmpty(SnapshotFile.Password.Read(file, new Secret(Password)));
    }

    // A password, when one is given, is held to the rules of every copy and
    // refused with each rule it breaks, by the names the page translates,
    // before anything is read or recorded; none at all is no password. Tried
    // with a short one, one holding the account's name and one holding the
    // computer's. A weak password would stand alone between a stolen file
    // with its key and every SQL password.
    [Fact]
    public async Task APasswordBreakingTheRules_IsRefusedBeforeAnythingHappens()
    {
        await AssertPasswordsAreRefusedAsync("/api/snapshot/export", "snapshot.passwordRefused", noneAllowed: true);
        Assert.True((await StatusAsync(Admin)).GetProperty("snapshotDue").GetBoolean());
    }

    // Put back on the computer that made it, a snapshot without a password
    // brings back every station, credential and account below its restorer
    // as they stood, and takes away what came since; the file, the answers
    // and the audit log show no value. This is what the snapshot is for: the
    // technician undoes a day's changes without asking anybody for a key.
    [Fact]
    public async Task ASnapshot_BringsEverythingBackOnItsComputer_AndShowsNoValue()
    {
        Host.SealStation("line-1", "{\"name\":\"Linea 1\"}");
        Credentials.Save("PLANTDB", TestCredential.Of(CredentialValue));
        byte[] file = await ExportAsync(Admin);

        Host.SealStation("line-2", "{}");
        Credentials.Save("PLANTDB", TestCredential.Of("Server=x;Password=AnotherOne"));
        await Host.SignedInAsync("Someone new", AccountPassword, Role.Observer);

        string shown = Encoding.Latin1.GetString(file);
        Assert.DoesNotContain("Linea 1", shown, StringComparison.Ordinal);
        Assert.DoesNotContain("UnaPasswordRiconoscibile", shown, StringComparison.Ordinal);
        Assert.DoesNotContain(AdminName, shown, StringComparison.Ordinal);

        HttpResponseMessage imported = await ImportAsync(Admin, file);
        Assert.Equal(HttpStatusCode.OK, imported.StatusCode);
        string answer = await imported.Content.ReadAsStringAsync(Ct);
        Assert.DoesNotContain("UnaPasswordRiconoscibile", answer, StringComparison.Ordinal);
        JsonElement summary = JsonElement.Parse(answer);
        Assert.Equal("line-1", Assert.Single(summary.GetProperty("stations").EnumerateArray()).GetString());
        Assert.Equal("PLANTDB", Assert.Single(summary.GetProperty("credentials").EnumerateArray()).GetString());
        Assert.Equal(2, summary.GetProperty("accounts").GetInt32());

        Assert.Equal(RestoreOutcome.Restored, await RestartAsync());

        var stations = new StationFolder(Host.Stations, Seal);
        Assert.Equal(["line-1"], stations.Ids());
        Assert.Equal("{\"name\":\"Linea 1\"}", await stations.ReadAsync("line-1", Ct));
        Assert.Equal(CredentialValue, Credentials.Open("PLANTDB").Value!.Connection.Reveal());
        IReadOnlyList<UserAccount>? accounts = UserStore.AccountsIn(Encoding.UTF8.GetString(AccessSetup.FolderIn(Host.Data, Seal).Open(UserStore.FileName).Value!));
        Assert.Equal([StudioHost.AdminName, AdminName], accounts!.Select(account => account.Name));

        foreach (string log in Directory.GetFiles(Host.Data, "*", SearchOption.AllDirectories).Where(path => path.Contains("audit", StringComparison.Ordinal)))
        {
            using var reader = new StreamReader(new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            string text = await reader.ReadToEndAsync(Ct);
            Assert.DoesNotContain("UnaPasswordRiconoscibile", text, StringComparison.Ordinal);
        }
    }

    // An administrator's restore, through the studio and the next start,
    // keeps the accounts of now that are not below them and brings back the
    // others as the snapshot holds them: an auditor added since stays, an
    // operator added since goes. Brought back whole, an administrator could
    // remove the auditor who reads the log on them.
    [Fact]
    public async Task AnAdministratorsRestore_KeepsTheAccountsNotBelowThem()
    {
        byte[] file = await ExportAsync(Admin);
        await Host.SignedInAsync("Auditor since", AccountPassword, Role.Auditor);
        await Host.SignedInAsync("Operator since", AccountPassword, Role.Operator);

        Assert.Equal(HttpStatusCode.OK, (await ImportAsync(Admin, file)).StatusCode);
        Assert.Equal(RestoreOutcome.Restored, await RestartAsync());

        IReadOnlyList<UserAccount>? accounts = UserStore.AccountsIn(Encoding.UTF8.GetString(AccessSetup.FolderIn(Host.Data, Seal).Open(UserStore.FileName).Value!));
        Assert.Equal([StudioHost.AdminName, AdminName, "Auditor since"], accounts!.Select(account => account.Name));
    }

    // The status of a waiting snapshot says pendingUnreadable false while it
    // can be read, with what it holds in pending; once its file is damaged
    // (a byte changed) it says pendingUnreadable true and pending null, so the
    // page offers to cancel it instead of showing a restore that cannot be
    // put in place. A damaged one passed off as good would be found out only
    // at the next start, and a good one called damaged would be thrown away.
    [Fact]
    public async Task AWaitingSnapshotThatCannotBeRead_IsSaidToBeUnreadable()
    {
        Assert.Equal(HttpStatusCode.OK, (await ImportAsync(Admin, await ExportAsync(Admin))).StatusCode);
        JsonElement good = await StatusAsync(Admin);
        Assert.False(good.GetProperty("pendingUnreadable").GetBoolean());
        Assert.NotEqual(JsonValueKind.Null, good.GetProperty("pending").ValueKind);
        string waiting = Assert.Single(Directory.GetFiles(Host.Data, PendingRestore.Name + DataSeal.Extension, SearchOption.AllDirectories));
        byte[] bytes = await File.ReadAllBytesAsync(waiting, Ct);
        bytes[^1] ^= 0xFF;
        await File.WriteAllBytesAsync(waiting, bytes, Ct);

        JsonElement damaged = await StatusAsync(Admin);

        Assert.True(damaged.GetProperty("pendingUnreadable").GetBoolean());
        Assert.Equal(JsonValueKind.Null, damaged.GetProperty("pending").ValueKind);
    }

    // The entries of an export and of an import say what the snapshot holds,
    // each yes or no as it is: an export says whether the file is under a
    // password, and both say which file it is by its SHA-256, so one altered in
    // between is told from the one taken, whether the audit log is copied
    // elsewhere, whether four eyes are on and whether DataRelay's own HTTPS
    // certificate is in. Tried with none kept and no password, then with all
    // kept and a password. An entry that said otherwise would be false for good
    // in a log that cannot be changed, and tell an auditor a file was protected
    // that was not. (The import's entry does not say whether its file was under
    // a password.)
    [Fact]
    public async Task TheEntries_SayWhatTheSnapshotHolds_YesOrNo()
    {
        async Task<string> NewestDetailAsync(AuditAction action) =>
            (await Host.Audit.FindAsync(new AuditQuery(), Ct)).First(each => each.Action == action).Detail!;

        File.Delete(Path.Combine(Host.Data, "https", "certificate.pfx"));
        byte[] plain = await ExportAsync(Admin);
        Assert.Equal(HttpStatusCode.OK, (await ImportAsync(Admin, plain)).StatusCode);
        string exported = await NewestDetailAsync(AuditAction.SnapshotExported);
        string imported = await NewestDetailAsync(AuditAction.SnapshotImported);
        string file = $", file SHA-256 {Convert.ToHexStringLower(SHA256.HashData(plain))}";
        Assert.EndsWith("under a password: no" + file, exported, StringComparison.Ordinal);
        Assert.EndsWith(file, imported, StringComparison.Ordinal);
        Assert.Contains("audit log copied elsewhere: no, four eyes on: no, own HTTPS certificate: no,", exported, StringComparison.Ordinal);
        Assert.Contains("audit log copied elsewhere: no, four eyes on: no, own HTTPS certificate: no,", imported, StringComparison.Ordinal);
        Assert.DoesNotContain("under a password", imported, StringComparison.Ordinal);

        Directory.CreateDirectory(Path.Combine(Host.Data, "https"));
        await File.WriteAllBytesAsync(Path.Combine(Host.Data, "https", "certificate.pfx"), [1], Ct);
        Directory.CreateDirectory(Path.Combine(Host.Data, "audit-copy"));
        await File.WriteAllBytesAsync(Path.Combine(Host.Data, "audit-copy", "target.sealed"), [1], Ct);
        await File.WriteAllBytesAsync(Path.Combine(Host.Data, "four-eyes.sealed"), [1], Ct);
        byte[] locked = await ExportAsync(Admin, Password);
        HttpClient owner = await Host.SignedInAsync("Second owner", AccountPassword, Role.Owner);
        Assert.Equal(HttpStatusCode.OK, (await ImportAsync(owner, locked, Password)).StatusCode);

        exported = await NewestDetailAsync(AuditAction.SnapshotExported);
        imported = await NewestDetailAsync(AuditAction.SnapshotImported);
        Assert.Contains("audit log copied elsewhere: yes, four eyes on: yes, own HTTPS certificate: yes,", exported, StringComparison.Ordinal);
        Assert.Contains("under a password: yes, ", exported, StringComparison.Ordinal);
        Assert.Contains("audit log copied elsewhere: yes, four eyes on: yes, own HTTPS certificate: yes,", imported, StringComparison.Ordinal);
    }

    // A snapshot under a password opens only with it: without one it asks for
    // it, with another it is refused, with its own it is taken, and neither
    // refusal leaves an entry. The password is what keeps a file that leaves
    // the plant closed to whoever later finds the key as well.
    [Fact]
    public async Task ASnapshotUnderAPassword_OpensOnlyWithIt()
    {
        byte[] file = await ExportAsync(Admin, Password);
        long before = await NewestSequenceAsync();

        Assert.Equal("snapshot.passwordNeeded", await CodeOfAsync(await ImportAsync(Admin, file)));
        Assert.Equal("snapshot.passwordMismatch", await CodeOfAsync(await ImportAsync(Admin, file, "Not the file's password 7")));
        Assert.Equal(before, await NewestSequenceAsync());

        Assert.Equal(HttpStatusCode.OK, (await ImportAsync(Admin, file, Password)).StatusCode);
    }

    // A snapshot restored here changes nothing until the service starts again, and
    // the status says one is waiting, what it holds and that a restart is asked
    // for; cancelling takes it away and is recorded once, and a second cancel says
    // there was nothing and records nothing. Changing the line as soon as a file is
    // uploaded would stop a plant in production; a restore forgotten would surprise
    // someone at the next blackout; an entry for a cancel that discarded nothing
    // would be false for good in a log that cannot be changed.
    [Fact]
    public async Task ARestore_WaitsForTheRestart_AndCanBeCancelled()
    {
        Host.SealStation("line-1", "{}");
        byte[] file = await ExportAsync(Admin);
        Host.SealStation("line-2", "{}");

        Assert.Equal(HttpStatusCode.OK, (await ImportAsync(Admin, file)).StatusCode);

        JsonElement waiting = (await StatusAsync(Admin)).GetProperty("pending");
        Assert.Equal("line-1", Assert.Single(waiting.GetProperty("stations").EnumerateArray()).GetString());
        Assert.Equal(2, Directory.GetFiles(Host.Stations, "*" + DataSeal.Extension).Length);

        Assert.Equal(HttpStatusCode.NoContent, (await StudioHost.PostAsync(Admin, "/api/snapshot/cancel")).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await StatusAsync(Admin)).GetProperty("pending").ValueKind);

        HttpResponseMessage again = await StudioHost.PostAsync(Admin, "/api/snapshot/cancel");
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("snapshot.nothingPending", await CodeOfAsync(again));
        Assert.Single(await Host.Audit.FindAsync(new AuditQuery(), Ct), each => each.Action == AuditAction.SnapshotRestoreCancelled);
    }

    // With four eyes on only an owner restores a snapshot: an administrator is
    // refused before the file is read, and nothing waits. Risk: stations
    // nobody approved put online by one person, or an account brought back
    // with a password they know, to approve with.
    [Fact]
    public async Task WithFourEyesOn_OnlyAnOwnerRestores()
    {
        byte[] file = await ExportAsync(Admin);
        HttpClient owner = await Host.SignedInAsync("Second owner", AccountPassword, Role.Owner);
        await StudioHost.PostAsync(owner, "/api/four-eyes/on");

        HttpResponseMessage refused = await ImportAsync(Admin, file);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("snapshot.ownerWithFourEyes", await CodeOfAsync(refused));
        Assert.Equal(JsonValueKind.Null, (await StatusAsync(Admin)).GetProperty("pending").ValueKind);
        Assert.Equal(HttpStatusCode.OK, (await ImportAsync(owner, file)).StatusCode);
    }

    // While a snapshot is being written or read, cancelling the one waiting is
    // refused as 409 snapshot.busy and the one waiting stays, recorded as not
    // cancelled; once the turn is let go the same request cancels it. Two
    // operations on the snapshot at once would discard a file that another is
    // reading.
    [Fact]
    public async Task WhileASnapshotIsBusy_CancellingIsRefused_AndTheOneWaitingStays()
    {
        byte[] file = await ExportAsync(Admin);
        Assert.Equal(HttpStatusCode.OK, (await ImportAsync(Admin, file)).StatusCode);

        IDisposable? held = Host.Service<InstallationSnapshot>().TryTakeTurn();
        Assert.NotNull(held);
        HttpResponseMessage busy = await StudioHost.PostAsync(Admin, "/api/snapshot/cancel");
        held.Dispose();

        Assert.Equal(HttpStatusCode.Conflict, busy.StatusCode);
        Assert.Equal("snapshot.busy", await CodeOfAsync(busy));
        Assert.NotEqual(JsonValueKind.Null, (await StatusAsync(Admin)).GetProperty("pending").ValueKind);
        Assert.DoesNotContain(await Host.Audit.FindAsync(new AuditQuery(), Ct), each => each.Action == AuditAction.SnapshotRestoreCancelled);
        Assert.Equal(HttpStatusCode.NoContent, (await StudioHost.PostAsync(Admin, "/api/snapshot/cancel")).StatusCode);
    }

    // Whatever cannot be restored is refused with its own reason and leaves no
    // entry and nothing waiting: not base64, a file of something else, a
    // snapshot of another computer's key, and two sealed here, one holding no
    // owner's account and one a file whose name is too long for the disk. A
    // file that passed would replace the plant's data folder at the next start.
    [Fact]
    public async Task WhatCannotBeRestored_IsRefused_AndNothingWaits()
    {
        byte[] otherKey;
        await using (StudioHost other = await StudioHost.StartAsync())
        {
            otherKey = await ExportAsync(await other.SignedInAsync("Someone else", AccountPassword, Role.Administrator));
        }

        byte[] noAdmin = SealedHere(new SnapshotContent
        {
            MadeAt = DateTimeOffset.UnixEpoch,
            Computer = "PC",
            Files = [new SnapshotEntry { Part = SnapshotPart.Accounts, Path = UserStore.FileName + DataSeal.Extension, Content = SealedUsers("{\"schemaVersion\":1,\"users\":[]}") }],
        });
        byte[] unwritable = SealedHere(new SnapshotContent
        {
            MadeAt = DateTimeOffset.UnixEpoch,
            Computer = "PC",
            Files =
            [
                new SnapshotEntry { Part = SnapshotPart.Accounts, Path = UserStore.FileName + DataSeal.Extension, Content = SealedUsers("""{"schemaVersion":1,"users":[{"name":"Ada","role":"Owner","grants":[],"passwordHash":"x","stamp":"s"}]}""") },
                new SnapshotEntry { Part = SnapshotPart.Stations, Path = new string('a', 300) + DataSeal.Extension, Content = [1] },
            ],
        });
        long before = await NewestSequenceAsync();

        Assert.Equal("snapshot.damaged", await CodeOfAsync(await StudioHost.PostAsync(Admin, "/api/snapshot/import", new { file = "not base64!" })));
        Assert.Equal("snapshot.damaged", await CodeOfAsync(await ImportAsync(Admin, Encoding.UTF8.GetBytes("a file of something else"))));
        Assert.Equal("snapshot.otherKey", await CodeOfAsync(await ImportAsync(Admin, otherKey)));
        Assert.Equal("snapshot.notRestorable", await CodeOfAsync(await ImportAsync(Admin, noAdmin)));
        Assert.Equal("snapshot.notRestorable", await CodeOfAsync(await ImportAsync(Admin, unwritable)));

        Assert.Equal(before, await NewestSequenceAsync());
        Assert.Equal(JsonValueKind.Null, (await StatusAsync(Admin)).GetProperty("pending").ValueKind);
    }

    // A new snapshot is asked for when none was made, when a station, a credential
    // or an account changed since, and stops being asked for once one is made;
    // looking at the status changes nothing. A page that never asked would let the
    // copy on the shelf quietly grow old; one that always asked would be ignored.
    [Fact]
    public async Task ANewSnapshot_IsAskedForWhenTheDataChanges()
    {
        async Task<bool> DueAsync() => (await StatusAsync(Admin)).GetProperty("snapshotDue").GetBoolean();

        Assert.True(await DueAsync());
        await ExportAsync(Admin);
        Assert.False(await DueAsync());
        Assert.False(await DueAsync());

        Host.SealStation("line-1", "{}");
        Assert.True(await DueAsync());
        await ExportAsync(Admin);
        Assert.False(await DueAsync());

        Credentials.Save("PLANTDB", TestCredential.Of(CredentialValue));
        Assert.True(await DueAsync());
        await ExportAsync(Admin);
        Assert.False(await DueAsync());

        await Host.SignedInAsync("Someone new", AccountPassword, Role.Observer);
        Assert.True(await DueAsync());
    }

    // A file the snapshot takes that stays unreadable through every attempt
    // stops the export with its own code and the file's path, and records
    // nothing; one released while the attempts last is waited for and taken.
    // Tried with a station held open by another stream, for good and for half
    // a second. Without the name nobody could put it right; without the wait
    // a backup agent's brief lock would turn a technician away.
    [Fact]
    public async Task AFileThatWillNotBeRead_IsWaitedFor_ThenNamed()
    {
        Host.SealStation("line-1", "{}");
        string station = Path.Combine(Host.Stations, "line-1" + DataSeal.Extension);
        long before = await NewestSequenceAsync();

        HttpResponseMessage refused;
        using (new FileStream(station, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            refused = await StudioHost.PostAsync(Admin, "/api/snapshot/export", new { });
        }

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        JsonElement refusal = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("snapshot.unreadable", refusal.GetProperty("code").GetString());
        Assert.Equal(station, refusal.GetProperty("values").GetProperty("file").GetString());
        Assert.Equal(before, await NewestSequenceAsync());

        Task<byte[]> export;
        using (new FileStream(station, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            export = ExportAsync(Admin);
            await Task.Delay(TimeSpan.FromMilliseconds(500), Ct);
        }

        Assert.NotEmpty(await export);
    }

    // With a key that will not open nothing could be read or kept, so export and
    // import are refused with one reason and the status says the key does not
    // work; an export would otherwise look fine and hold nothing. Tried with the
    // key damaged while the studio runs, whoever is signed in staying so.
    [Fact]
    public async Task WithoutAWorkingKey_NothingIsWrittenOrRead()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        HttpClient admin = await host.SignedInAsync(AdminName, AccountPassword, Role.Administrator);
        await File.WriteAllBytesAsync(Path.Combine(host.Secrets, "data.key"), [1, 2, 3], Ct);

        Assert.False((await StatusAsync(admin)).GetProperty("keyWorks").GetBoolean());
        Assert.Equal("snapshot.keyUnavailable", await CodeOfAsync(await StudioHost.PostAsync(admin, "/api/snapshot/export", new { })));
        Assert.Equal("snapshot.keyUnavailable", await CodeOfAsync(await ImportAsync(admin, [1])));
    }

    // A data folder with a file no restore could put back is refused when the
    // snapshot is taken, with nothing recorded: tried with a trusted PLC's
    // certificate whose name leaves no room for the ending a save adds. Risk: a
    // plant whose every snapshot succeeds, and that finds out the day it needs
    // one that none can be restored.
    [Fact]
    public async Task ASnapshotThatCouldNotBeRestored_IsRefusedAtExport()
    {
        string certificates = Path.Combine(Host.Protocols, "opcUa", "trusted", "certs");
        Directory.CreateDirectory(certificates);
        await File.WriteAllTextAsync(Path.Combine(certificates, new string('p', 247) + ".der"), "plc", Ct);

        HttpResponseMessage response = await StudioHost.PostAsync(Admin, "/api/snapshot/export", new { });

        Assert.Equal((HttpStatusCode.BadRequest, "snapshot.notRestorable"), (response.StatusCode, await CodeOfAsync(response)));
        Assert.Empty(await Host.Audit.FindAsync(new AuditQuery(Action: AuditAction.SnapshotExported), Ct));
    }

    // A data folder too large to bring back is refused at export rather than
    // written as a file a restore would turn away, with its own reason: found out
    // only on the day it is needed, that file would have saved nothing. Tried with
    // one station larger than the limit.
    [Fact]
    public async Task ADataFolderTooLargeToBringBack_IsRefusedAtExport()
    {
        Host.SealStation("huge", new string('x', InstallationSnapshot.MaxFileBytes));

        HttpResponseMessage response = await StudioHost.PostAsync(Admin, "/api/snapshot/export", new { });

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("snapshot.tooLarge", await CodeOfAsync(response));
    }

    // Whoever may take only snapshots is told when the key copy is missing,
    // since on another computer, or once the key is lost, a snapshot opens
    // only with the data key it never holds: the maintainer
    // sees the flag turn off once the owner has made one.
    [Fact]
    public async Task TheStatus_SaysWhenTheKeyCopyIsDue()
    {
        HttpClient holder = await Host.SignedInAsync("Maintainer", AccountPassword, Role.Maintainer);
        HttpClient owner = await Host.SignedInAsync("Owner", AccountPassword, Role.Owner);

        Assert.True((await StatusAsync(holder)).GetProperty("keyCopyDue").GetBoolean());

        Assert.Equal(HttpStatusCode.OK, (await StudioHost.PostAsync(owner, "/api/key-copy/export", new { password = Password, ownPassword = AccountPassword })).StatusCode);

        Assert.False((await StatusAsync(holder)).GetProperty("keyCopyDue").GetBoolean());
    }

    private byte[] SealedHere(SnapshotContent content) => new SnapshotFile(Seal, CheapHashing.Snapshot).Write(content, null);

    private byte[] SealedUsers(string users)
    {
        SealedFolder scratch = AccessSetup.FolderIn(Path.Combine(Host.Data, "scratch"), Seal);
        scratch.Write(UserStore.FileName, Encoding.UTF8.GetBytes(users));
        return File.ReadAllBytes(scratch.PathOf(UserStore.FileName));
    }
}
