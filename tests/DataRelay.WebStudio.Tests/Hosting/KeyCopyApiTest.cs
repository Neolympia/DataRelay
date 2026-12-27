using System.Net;
using System.Text.Json;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.KeyCopy;
using DataRelay.WebStudio.Tests.Access;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

// The key copy as the studio offers it, against the product as it runs.
public sealed class KeyCopyApiTest : SignedInAdministrator
{
    private const string Password = "Forno linea 3: pressa ferma!";

    private static readonly object Export = new { password = Password, ownPassword = AccountPassword };

    protected override Role SignedInAs => Role.Owner;

    // The studio built as the product builds it writes its copy at exactly
    // 600 000 iterations: a reader at 599 999 derives another key and cannot
    // open the file, one at the full cost opens it. The other tests here run
    // at a lower cost; if that cost leaked into the product, a stolen copy
    // would be that much faster to break.
    [Fact]
    public async Task TheProductsCopy_IsWrittenAtTheFullCost()
    {
        await using StudioHost host = await StudioHost.StartAsync(fullKeyCopyCost: true);
        HttpClient admin = await host.SignedInAsync(AdminName, AccountPassword, Role.Owner);

        byte[] file = await ExportAsync(admin);

        PasswordFileException refused = Assert.Throws<PasswordFileException>(() => PasswordFile.AtCost(KeyCopyFile.Header, 599_999).Read(file, new Secret(Password)));
        Assert.Equal(PasswordFileRefusal.PasswordMismatch, refused.Refusal);
        Assert.Equal(DataSeal.KeySize, new KeyCopyFile(KeyCopyFile.Password).Read(file, new Secret(Password)).Length);
    }

    // Only the owner sees the key copy or writes one, and nobody without a
    // session: whoever holds the copy and its password, with a snapshot or the
    // data folder, reads every account, credential and station, and seals a
    // snapshot of their own making, so an administrator could make themselves
    // an owner. Tried with every other role - observer, operator, maintainer,
    // integrator, administrator, auditor - and with no session.
    [Fact]
    public async Task OnlyTheOwner_SeesOrMakesAKeyCopy()
    {
        Role[] others = [Role.Observer, Role.Operator, Role.Maintainer, Role.Integrator, Role.Administrator, Role.Auditor];
        foreach (Role role in others)
        {
            HttpClient refused = await Host.SignedInAsync(role.ToString(), AccountPassword, role);
            Assert.Equal(HttpStatusCode.Forbidden, (await refused.GetAsync("/api/key-copy", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await StudioHost.PostAsync(refused, "/api/key-copy/export", Export)).StatusCode);
        }

        HttpClient nobody = Host.NewClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await nobody.GetAsync("/api/key-copy", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await StudioHost.PostAsync(nobody, "/api/key-copy/export", Export)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Admin.GetAsync("/api/key-copy", Ct)).StatusCode);
    }

    // A copy is written only for who types their own account's password again,
    // and a wrong one, or none, is recorded and counted like at the sign-in:
    // the data key opens everything DataRelay keeps, so a session left open on
    // a shared panel, or taken by somebody else, must not be enough to carry
    // it away.
    [Fact]
    public async Task ACopy_TakesTheOwnersPasswordAgain()
    {
        foreach (string? own in new[] { null, "not the right password" })
        {
            HttpResponseMessage response = await StudioHost.PostAsync(Admin, "/api/key-copy/export", new { password = Password, ownPassword = own });
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal("access.wrongCredentials", (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
        }

        AuditEntry[] entries = [.. await Host.Audit.FindAsync(new AuditQuery(Actor: AdminName), Ct)];
        Assert.Equal(2, entries.Count(each => each.Action == AuditAction.WrongPassword));
        Assert.DoesNotContain(entries, each => each.Action == AuditAction.KeyCopyExported);
        await ExportAsync(Admin);
    }

    // A password that breaks a rule of the key copy is refused with every rule
    // it breaks, by the names the page translates, before the key is read or
    // anything recorded; the account's name and this computer's count among
    // the words refused, and the status names that computer so the page
    // judges the same words before sending. Tried with no password, a short
    // one, one holding the account's name and one holding the computer's.
    [Fact]
    public async Task APasswordBreakingTheRules_IsRefusedWithEveryRule_BeforeAnythingHappens()
    {
        await AssertPasswordsAreRefusedAsync("/api/key-copy/export", "keyCopy.passwordRefused");
        JsonElement status = await StatusAsync(Admin);
        Assert.True(status.GetProperty("copyDue").GetBoolean());
        Assert.Equal(JsonValueKind.Null, status.GetProperty("lastCopy").ValueKind);
        Assert.Equal(Environment.MachineName, status.GetProperty("computer").GetString());
    }

    // An export is the data key in use, in a file the password opens, named
    // for this computer; it is recorded with who made it and the key's name
    // (DataSeal.IdOf), never the key nor the password, and no copy of the file
    // is left in the data folder; and the page stops asking for a copy. A key
    // or password in the log, or a copy left beside what it opens, would hand
    // both halves to whoever reads the folder.
    [Fact]
    public async Task AnExport_HoldsTheKeyInUse_IsRecorded_AndTheCopyIsNoLongerDue()
    {
        HttpResponseMessage response = await StudioHost.PostAsync(Admin, "/api/key-copy/export", Export);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(Environment.MachineName, response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName, StringComparison.Ordinal);
        byte[] file = await response.Content.ReadAsByteArrayAsync(Ct);
        byte[] key = new KeyCopyFile(CheapHashing.ForKeyCopy).Read(file, new Secret(Password));
        Assert.Equal(Host.Seal.KeyId, DataSeal.IdOf(key));

        AuditEntry entry = Assert.Single(await Host.Audit.FindAsync(new AuditQuery(Actor: AdminName), Ct), each => each.Action == AuditAction.KeyCopyExported);
        Assert.Equal(Host.Seal.KeyId, entry.Detail);
        Assert.All(Directory.GetFiles(Host.AuditDirectory, "*", SearchOption.AllDirectories), log =>
        {
            string text = File.ReadAllText(log);
            Assert.DoesNotContain(Password, text, StringComparison.Ordinal);
            Assert.DoesNotContain(Convert.ToHexString(key), text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(Convert.ToBase64String(key), text, StringComparison.Ordinal);
        });
        // The local channel's socket is no file to read, and holds nothing.
        string channel = Path.Combine(Host.Data, ChannelAddress.FolderName);
        Assert.DoesNotContain(Directory.GetFiles(Host.Data, "*", SearchOption.AllDirectories).Where(each => !each.StartsWith(channel, StringComparison.Ordinal)), each => File.ReadAllBytes(each).AsSpan().SequenceEqual(file));

        JsonElement status = await StatusAsync(Admin);
        Assert.False(status.GetProperty("copyDue").GetBoolean());
        Assert.NotEqual(JsonValueKind.Null, status.GetProperty("lastCopy").ValueKind);
    }

    // The page asks for a copy again whenever the last one does not name the
    // key in use (after starting over, or a key put back from a copy of
    // another), and when the record of the last copy cannot be read; the
    // snapshot page says the same. A copy that cannot give back the key in
    // use must never look sufficient: with the key lost, it would restore
    // nothing that was kept.
    [Fact]
    public async Task TheCopyIsDueAgain_WhenItNamesAnotherKey_OrItsRecordIsUnreadable()
    {
        await ExportAsync(Admin);
        Assert.False((await SnapshotStatusAsync()).GetProperty("keyCopyDue").GetBoolean());

        LastKeyCopy.In(Host.Data).Remember(DateTimeOffset.UtcNow, DataSeal.IdOf(new byte[DataSeal.KeySize]));
        Assert.True((await StatusAsync(Admin)).GetProperty("copyDue").GetBoolean());
        Assert.True((await SnapshotStatusAsync()).GetProperty("keyCopyDue").GetBoolean());

        await ExportAsync(Admin);
        Assert.False((await StatusAsync(Admin)).GetProperty("copyDue").GetBoolean());

        await File.WriteAllTextAsync(Path.Combine(Host.Data, "key-copy", "last-copy.json"), "{ not json", Ct);
        JsonElement status = await StatusAsync(Admin);
        Assert.True(status.GetProperty("copyDue").GetBoolean());
        Assert.Equal(JsonValueKind.Null, status.GetProperty("lastCopy").ValueKind);
    }

    // A record of the last copy that cannot be written does not fail the
    // export: the copy was made and audited, so it is answered with its file,
    // and the page only asks for a copy again. Risk: a person told the export
    // failed when the file exists and the log says it was made, and made to
    // export again. Tried with a directory where last-copy.json goes.
    [Fact]
    public async Task ARecordThatCannotBeWritten_DoesNotFailTheExport()
    {
        Directory.CreateDirectory(Path.Combine(Host.Data, "key-copy", "last-copy.json"));

        byte[] file = await ExportAsync(Admin);

        Assert.Equal(Host.Seal.KeyId, DataSeal.IdOf(new KeyCopyFile(CheapHashing.ForKeyCopy).Read(file, new Secret(Password))));
        Assert.Single(await Host.Audit.FindAsync(new AuditQuery(Action: AuditAction.KeyCopyExported), Ct));
    }

    // A body past the limit is refused before it is read: a key copy is under
    // a hundred bytes, and a request must cost no more than its size allows.
    [Fact]
    public async Task ABodyPastTheLimit_IsRefusedBeforeItIsRead()
    {
        HttpResponseMessage response = await StudioHost.PostAsync(Admin, "/api/key-copy/export", new { password = new string('A', KeyCopyEndpoints.MaxBodyBytes) });

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    // The copy goes only to the account as it was when its password was
    // checked, and still the owner's: once it is no longer an owner, or has
    // another password, nothing is written and the log holds no copy. Risk: an
    // owner losing the role leaving with the key that opens everything.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACopy_AfterTheAccountChanged_IsNotWritten(bool demoted)
    {
        await Host.SignedInAsync("Lucia", "Lucia's long enough secret", Role.Owner);
        UserAccount verified = Host.Users.Find("Lucia")!;
        var by = new AuditActor(AdminName, AuditActor.Session, "127.0.0.1");
        await (demoted
            ? Host.Users.SetAccessAsync("Lucia", Role.Administrator, [], by, Ct)
            : Host.Users.SetOwnPasswordAsync(verified, "another long password", by, Ct));

        IResult answer = await KeyCopyEndpoints.GiveAsync(verified, new Secret(Password), by, Host.Service<KeyCopies>(), Host.Users, Host.Audit, Ct);

        Assert.IsType<UnauthorizedHttpResult>(answer);
        Assert.Empty(await Host.Audit.FindAsync(new AuditQuery(Action: AuditAction.KeyCopyExported), Ct));
    }

    // While a copy is being written, another is turned away as busy rather
    // than queued, and goes through once the first is done: each costs
    // seconds of the service's processor.
    [Fact]
    public async Task OneCopyAtATime_TheOtherIsTurnedAway()
    {
        using (Host.Service<KeyCopies>().TryTakeTurn())
        {
            HttpResponseMessage response = await StudioHost.PostAsync(Admin, "/api/key-copy/export", Export);
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("keyCopy.busy", (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
        }

        await ExportAsync(Admin);
    }

    private static async Task<byte[]> ExportAsync(HttpClient client)
    {
        HttpResponseMessage response = await StudioHost.PostAsync(client, "/api/key-copy/export", Export);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadAsByteArrayAsync(Ct);
    }

    private static async Task<JsonElement> StatusAsync(HttpClient client) =>
        await client.GetFromJsonAsync<JsonElement>("/api/key-copy", Ct);

    private async Task<JsonElement> SnapshotStatusAsync() =>
        await Admin.GetFromJsonAsync<JsonElement>("/api/snapshot", Ct);
}
