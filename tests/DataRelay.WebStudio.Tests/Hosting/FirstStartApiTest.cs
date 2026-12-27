using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.FirstStart;
using DataRelay.WebStudio.Hosting;
using DataRelay.WebStudio.KeyCopy;
using DataRelay.WebStudio.Snapshot;
using DataRelay.WebStudio.Tests.Access;
using DataRelay.WebStudio.Tests.Common;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

// A fresh installation restored from a snapshot and its key copy, against
// the product as it runs: both come from another installation, as they would
// from the computer being replaced.
public sealed class FirstStartApiTest : IAsyncDisposable
{
    private const string SnapshotPassword = "Pressa 2 ferma: linea vuota!";

    private static readonly TrustedProxies ThisMachine = TrustedProxies.Parse("127.0.0.1", out _)!;

    private readonly List<StudioHost> _hosts = [];
    private readonly List<string> _handed = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        foreach (StudioHost host in _hosts)
        {
            await host.DisposeAsync();
        }

        foreach (string folder in _handed)
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // A first start given a key copy and a snapshot taken under its key puts
    // that key in place of the one made here, sets aside what was kept under
    // the one made here, and leaves the snapshot waiting; the log's first
    // entry under the new key records it, made at the first start from where
    // the request came. The gate stays shut and the process stops to start
    // again; that start brings back the accounts of the snapshot. The answer
    // names the one folder set aside, the log's first entry starts with it,
    // the restore counts as a key copy made here (the last copy's record
    // holds the key now in use), and the entry of the start that puts the
    // snapshot in place says it was asked at the first start, from where.
    // Otherwise a new computer could never open a snapshot of the one it
    // replaces, and a restore would be told to make a copy it already holds.
    [Fact]
    public async Task ARestoreAtTheFirstStart_TakesTheCopysKey_AndTheSnapshotWaitsForTheNextStart()
    {
        StudioHost source = await StartAsync();
        (byte[] copy, byte[] snapshot) = await FirstStartCopies.OfAsync(source);
        StudioHost target = await StartAsync();
        string? madeHere = target.Seal.KeyId;

        HttpResponseMessage response = await RestoreAsync(target, copy, snapshot);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEqual(madeHere, target.Seal.KeyId);
        Assert.Equal(source.Seal.KeyId, target.Seal.KeyId);
        string setAside = Path.GetFullPath(Assert.Single(Directory.GetDirectories(Path.Combine(target.Data, "set-aside"))));
        Assert.Equal(setAside, Path.GetFullPath((await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("setAsideIn").GetString()!));
        Assert.True(target.Service<InstallationSnapshot>().IsPending);
        Assert.Equal(source.Seal.KeyId, LastKeyCopy.In(target.Data).Read()?.DataKey);
        AuditEntry entry = Assert.Single(await target.Audit.FindAsync(new AuditQuery(), Ct));
        Assert.Equal(AuditAction.InstallationRestored, entry.Action);
        string detail = entry.Detail ?? string.Empty;
        Assert.Equal(setAside, Path.GetFullPath(detail[..detail.IndexOf(';', StringComparison.Ordinal)]));
        Assert.Equal(1, entry.Sequence);
        Assert.Equal(new AuditActor(null, AuditActor.Setup, "127.0.0.1"), entry.Actor);
        Assert.True(target.Service<SetupGate>().Restoring);
        Assert.False(target.Service<SetupGate>().IsOpen);
        await AssertAskedToStartAgainAsync(target);

        await RestartAsync(target);
        using (var after = new AuditLog(Path.Combine(target.Data, "audit-after"), target.Seal, TimeProvider.System))
        {
            AuditEntry restored = Assert.Single(await after.FindAsync(new AuditQuery(), Ct), each => each.Action == AuditAction.SnapshotRestored);
            Assert.Contains("Asked by the first start, from 127.0.0.1, as Owner, at ", restored.Detail, StringComparison.Ordinal);
        }

        using UserStore users = await UserStore.OpenAsync(AccessSetup.FolderIn(target.Data, target.Seal), target.Audit, CheapHashing.Iterations, Ct);
        Assert.NotNull(users.Find(StudioHost.AdminName));
    }

    // Both files are read before anything changes, so each of these is
    // refused with the code the page translates, leaving the key made here,
    // no snapshot waiting, nothing set aside, the gate open and the log
    // empty: a wrong copy password, no copy password, a copy that is not one,
    // a snapshot of another installation, a snapshot under a password given
    // none or a wrong one, and a snapshot that is not one. A restore of a
    // pair that does not belong together would leave a computer with a key
    // that opens nothing it was given.
    [Fact]
    public async Task WhatDoesNotBelongTogether_IsRefused_AndNothingChanges()
    {
        StudioHost source = await StartAsync();
        (byte[] copy, byte[] snapshot) = await FirstStartCopies.OfAsync(source, SnapshotPassword);
        (_, byte[] otherSnapshot) = await FirstStartCopies.OfAsync(await StartAsync());
        StudioHost target = await StartAsync();
        string? madeHere = target.Seal.KeyId;

        (string Code, object Body)[] cases =
        [
            ("keyCopy.passwordMismatch", FirstStartCopies.Body(copy, "Not the copy's password 1!", snapshot, SnapshotPassword)),
            ("keyCopy.passwordMismatch", FirstStartCopies.Body(copy, null, snapshot, SnapshotPassword)),
            ("keyCopy.damaged", FirstStartCopies.Body([1, 2, 3], FirstStartCopies.CopyPassword, snapshot, SnapshotPassword)),
            ("firstStart.notTogether", FirstStartCopies.Body(copy, FirstStartCopies.CopyPassword, otherSnapshot, null)),
            ("snapshot.passwordNeeded", FirstStartCopies.Body(copy, FirstStartCopies.CopyPassword, snapshot, null)),
            ("snapshot.passwordMismatch", FirstStartCopies.Body(copy, FirstStartCopies.CopyPassword, snapshot, "Not the snapshot's 1!")),
            ("snapshot.damaged", FirstStartCopies.Body(copy, FirstStartCopies.CopyPassword, [1, 2, 3], null)),
        ];

        foreach ((string code, object body) in cases)
        {
            HttpResponseMessage refused = await StudioHost.PostAsync(target.NewClient(), "/api/first-start/restore", body);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal(code, await CodeOfAsync(refused));
        }

        await AssertUntouchedAsync(target, madeHere);
    }

    // Once an account exists the restore is refused, like a second first
    // account, and nothing changes; without the studio's header it is refused
    // before anything is read. Otherwise anyone reaching the page could put
    // accounts of their own in place of the installation's.
    [Fact]
    public async Task ARestore_IsOnlyForAFirstStart_AskedByTheStudio()
    {
        StudioHost source = await StartAsync();
        (byte[] copy, byte[] snapshot) = await FirstStartCopies.OfAsync(source);
        StudioHost target = await StartAsync();
        string? madeHere = target.Seal.KeyId;

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/first-start/restore") { Content = JsonContent.Create(FirstStartCopies.Body(copy, FirstStartCopies.CopyPassword, snapshot, null)) };
        Assert.Equal(HttpStatusCode.Forbidden, (await target.ForeignPageOf(target.NewClient()).SendAsync(request, Ct)).StatusCode);
        await AssertUntouchedAsync(target, madeHere);

        await target.AdminAsync();
        HttpResponseMessage refused = await RestoreAsync(target, copy, snapshot);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("access.setupAlreadyDone", await CodeOfAsync(refused));
        Assert.Equal(madeHere, target.Seal.KeyId);
        Assert.False(target.Service<InstallationSnapshot>().IsPending);
    }

    // From another computer, here a client behind a trusted proxy, the
    // restore needs the one-time code from DataRelay's log, as the first
    // account does: refused without it, done with it. It brings accounts as
    // powerful as the first one.
    [Fact]
    public async Task FromAnotherComputer_ARestoreNeedsTheCode()
    {
        StudioHost source = await StartAsync();
        (byte[] copy, byte[] snapshot) = await FirstStartCopies.OfAsync(source);
        StudioHost target = await StartAsync(ThisMachine);
        string? madeHere = target.Seal.KeyId;

        HttpResponseMessage refused = await StudioHost.PostAsync(target.NewClient(), "/api/first-start/restore", FirstStartCopies.Body(copy, FirstStartCopies.CopyPassword, snapshot, null), forwardedFor: "192.168.1.50", forwardedProto: "https");
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("access.setupNeedsCode", await CodeOfAsync(refused));
        await AssertUntouchedAsync(target, madeHere);

        string code = target.Service<SetupGate>().Code!;
        HttpClient withCode = target.NewClient();
        withCode.DefaultRequestHeaders.Add(FirstStartEndpoints.CodeHeader, code);
        HttpResponseMessage done = await StudioHost.PostAsync(withCode, "/api/first-start/restore", FirstStartCopies.Body(copy, FirstStartCopies.CopyPassword, snapshot, null), forwardedFor: "192.168.1.50", forwardedProto: "https");
        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        Assert.Equal(source.Seal.KeyId, target.Seal.KeyId);
    }

    // A restore that may not go on, for want of the code or because an
    // account exists already, is refused before its body is read: tried with
    // a body that never comes, whose request would otherwise wait for it.
    // Nobody is signed in on this route, and whoever reaches the page could
    // fill the memory with bodies of the largest size, 64 MB each.
    [Fact]
    public async Task ARestoreThatMayNotGoOn_IsRefusedBeforeItsBodyIsRead()
    {
        StudioHost target = await StartAsync(ThisMachine);

        string noCode = await NeverSentAsync(target);
        await target.AdminAsync();
        string alreadyDone = await NeverSentAsync(target);

        Assert.Equal("access.setupNeedsCode", noCode);
        Assert.Equal("access.setupAlreadyDone", alreadyDone);
    }

    // The answer to a restore whose headers promise a body of the largest
    // size and whose body never comes, as far as its code. Over a socket:
    // HttpClient hands an answer over only once the whole body has gone.
    private static async Task<string> NeverSentAsync(StudioHost target)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        patience.CancelAfter(TimeSpan.FromSeconds(20));
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, new Uri(target.Urls.First(url => url.Contains("127.0.0.1", StringComparison.Ordinal))).Port, patience.Token);
        await using NetworkStream stream = client.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes(
            $"POST /api/first-start/restore HTTP/1.1\r\nHost: localhost\r\nX-DataRelay: 1\r\nX-Forwarded-For: 192.168.1.50\r\nX-Forwarded-Proto: https\r\nContent-Type: application/json\r\nContent-Length: {FirstStartEndpoints.MaxBodyBytes}\r\n\r\n"), patience.Token);

        using var reader = new StreamReader(stream);
        while (await reader.ReadLineAsync(patience.Token) is { } line)
        {
            if (line.StartsWith('{'))
            {
                using JsonDocument refusal = JsonDocument.Parse(line);
                return refusal.RootElement.GetProperty("code").GetString()!;
            }
        }

        return "no answer";
    }

    // While a restore waits for the next start, the page is told so and the
    // first account is refused with a code of its own: the snapshot would
    // replace that account at once.
    [Fact]
    public async Task WhileARestoreWaits_NoFirstAccountIsCreated()
    {
        StudioHost target = await StartAsync();
        using IDisposable? turn = target.Service<SetupGate>().TryTake();
        Assert.NotNull(turn);
        target.Service<SetupGate>().Restore();

        JsonElement access = await target.NewClient().GetFromJsonAsync<JsonElement>("/api/access", Ct);
        HttpResponseMessage refused = await StudioHost.PostAsync(target.NewClient(), "/api/access/setup", new { name = "Admin", password = StudioHost.AdminPassword });

        Assert.True(access.GetProperty("restarting").GetBoolean());
        Assert.False(access.GetProperty("setupRequired").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("firstStart.restarting", await CodeOfAsync(refused));
        Assert.True(target.Users.IsEmpty);
    }

    // Where a key is handed over, it protects the data key as DPAPI does, so
    // a restore at the first start takes the copy's key there too, under
    // whatever key is handed over: the installation does not have to be
    // handed the key of the one the copy came from. Otherwise a container or
    // a systemd service could not be restored from its own page.
    [Fact]
    public async Task WithAHandedOverKey_ARestoreTakesTheCopysKey()
    {
        StudioHost source = await StartAsync();
        (byte[] copy, byte[] snapshot) = await FirstStartCopies.OfAsync(source);
        string? sourceKeyId = source.Seal.KeyId;

        StudioHost other = await StartAsync(handedKey: [.. Enumerable.Repeat((byte)7, DataSeal.KeySize)]);
        Assert.Equal(HttpStatusCode.OK, (await RestoreAsync(other, copy, snapshot)).StatusCode);
        Assert.True(other.Service<InstallationSnapshot>().IsPending);
        Assert.Equal(sourceKeyId, other.Seal.KeyId);
    }

    // A restore under the key already in use sets nothing aside and moves no
    // log: the answer's setAsideIn is null and the entry says "nothing set
    // aside" and "no log moved" before the key's name. Tried by running the
    // restore again, with the same copy's key, once one is in place. Naming a
    // folder that was never made would send the administrator looking for
    // what was not kept.
    [Fact]
    public async Task ARestoreUnderTheKeyInUse_SetsNothingAside()
    {
        StudioHost source = await StartAsync();
        (byte[] copy, byte[] snapshot) = await FirstStartCopies.OfAsync(source);
        StudioHost target = await StartAsync();
        Assert.Equal(HttpStatusCode.OK, (await RestoreAsync(target, copy, snapshot)).StatusCode);
        FirstStartRestore restore = target.Service<FirstStartRestore>();
        byte[] key = restore.OpenCopy(copy, new Secret(FirstStartCopies.CopyPassword));
        SnapshotContent content = restore.ReadSnapshot(key, snapshot, null);

        FirstStartRestore.Restored again = await restore.RunAsync(key, content, target.Audit, new AuditActor(null, AuditActor.Setup, "127.0.0.1"));

        Assert.Null(again.SetAsideIn);
        AuditEntry entry = (await target.Audit.FindAsync(new AuditQuery(), Ct))[0];
        Assert.Equal(AuditAction.InstallationRestored, entry.Action);
        Assert.StartsWith($"nothing set aside; no log moved; {DataSeal.IdOf(key)}; ", entry.Detail, StringComparison.Ordinal);
    }

    // Two restores asked at once put one in place: the other is refused,
    // one key goes in, one folder is set aside and the log holds one entry.
    // Otherwise the second would replace the key again and overwrite the
    // snapshot waiting, after the first was told it had succeeded.
    [Fact]
    public async Task TwoRestoresAtOnce_PutOneInPlace()
    {
        StudioHost source = await StartAsync();
        (byte[] copy, byte[] snapshot) = await FirstStartCopies.OfAsync(source);
        StudioHost target = await StartAsync();

        HttpResponseMessage[] responses = await Task.WhenAll(RestoreAsync(target, copy, snapshot), RestoreAsync(target, copy, snapshot));

        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
        Assert.Single(Directory.GetDirectories(Path.Combine(target.Data, "set-aside")));
        Assert.Single(await target.Audit.FindAsync(new AuditQuery(), Ct));
    }

    // A first account and a restore asked at once never both happen: either
    // the account exists and the key made here is still in use, or the
    // restore is in place and no account exists. Otherwise the account would
    // be signed in and then vanish with the key it was sealed under.
    [Fact]
    public async Task AFirstAccountAndARestoreAtOnce_NeverBothHappen()
    {
        StudioHost source = await StartAsync();
        (byte[] copy, byte[] snapshot) = await FirstStartCopies.OfAsync(source);
        StudioHost target = await StartAsync();
        string? madeHere = target.Seal.KeyId;

        Task<HttpResponseMessage> restore = RestoreAsync(target, copy, snapshot);
        Task<HttpResponseMessage> setup = StudioHost.PostAsync(target.NewClient(), "/api/access/setup", new { name = "Admin", password = StudioHost.AdminPassword });
        HttpResponseMessage[] responses = await Task.WhenAll(restore, setup);

        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
        if (responses[0].StatusCode == HttpStatusCode.OK)
        {
            Assert.True(target.Users.IsEmpty);
            Assert.Equal(source.Seal.KeyId, target.Seal.KeyId);
        }
        else
        {
            Assert.False(target.Users.IsEmpty);
            Assert.Equal(madeHere, target.Seal.KeyId);
        }
    }

    // A restore that fails as the key goes in, here the keeper refusing to
    // protect it once a key is in use, is answered with a code of its own
    // and leaves the key made here in use with nothing set aside, nothing
    // waiting and the gate open, so the first start can go on. The answer
    // carries the keeper's own words as values.reason, for the page to show.
    // Otherwise the page would wait for a restart that never comes, with what
    // was kept moved away from its key.
    [Fact]
    public async Task ARestoreThatFails_LeavesTheFirstStartAsItWas()
    {
        StudioHost source = await StartAsync();
        (byte[] copy, byte[] snapshot) = await FirstStartCopies.OfAsync(source);
        StudioHost target = await StudioHost.StartAsync(keeper: new ProtectsOnce());
        _hosts.Add(target);
        System.Security.Cryptography.CryptographicOperations.ZeroMemory(target.Seal.KeyForCopy());
        string? madeHere = target.Seal.KeyId;
        Assert.NotNull(madeHere);

        HttpResponseMessage refused = await RestoreAsync(target, copy, snapshot);

        Assert.Equal(HttpStatusCode.InternalServerError, refused.StatusCode);
        JsonElement body = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("firstStart.notRestored", body.GetProperty("code").GetString());
        Assert.Contains("The keeper refused.", body.GetProperty("values").GetProperty("reason").GetString(), StringComparison.Ordinal);
        Assert.Equal(madeHere, target.Seal.KeyId);
        Assert.False(Directory.Exists(Path.Combine(target.Data, "set-aside")));
        Assert.False(target.Service<InstallationSnapshot>().IsPending);
        Assert.True(target.Service<SetupGate>().IsOpen);
        Assert.False(target.Service<StartAgain>().Asked);
    }

    // At a first start, whatever JSON the bodies of a restore and of the first
    // account hold, edited from real ones, the page answers below 500 or with
    // a refusal naming the fault it met, never with an exception nobody
    // answered: the person installing is the one to fix the request, and a
    // bare 500 would not say what. Each seed carries a password that is
    // refused (the copy's wrong, the account's too short), so each body is
    // read through to that check instead of the first one that passes
    // closing the gate on the others.
    [Fact]
    public async Task AtTheFirstStart_AnyBody_IsAnsweredOrRefusedWithAReason()
    {
        StudioHost source = await StartAsync();
        (byte[] copy, byte[] snapshot) = await FirstStartCopies.OfAsync(source);
        StudioHost target = await StartAsync();
        HttpClient client = target.NewClient();

        string? restored = await BodyFuzz.FailureAsync(client, HttpMethod.Post, "/api/first-start/restore", JsonSerializer.Serialize(FirstStartCopies.Body(copy, "Not the copy's password 1!", snapshot, null)), Ct);
        string? setUp = await BodyFuzz.FailureAsync(client, HttpMethod.Post, "/api/access/setup", JsonSerializer.Serialize(new { name = "Admin", password = "short", language = "it", keyPasswords = false }), Ct);

        Assert.True(restored is null, restored);
        Assert.True(setUp is null, setUp);
    }

    private async Task<StudioHost> StartAsync(TrustedProxies? proxies = null, byte[]? handedKey = null)
    {
        IDataKeyKeeper? keeper = null;
        if (handedKey is not null)
        {
            string handed = Directory.CreateTempSubdirectory("datarelay-handed-").FullName;
            _handed.Add(handed);
            await File.WriteAllBytesAsync(Path.Combine(handed, HandedOverKeyKeeper.CredentialName), handedKey, Ct);
            keeper = new HandedOverKeyKeeper(handed);
        }

        StudioHost host = await StudioHost.StartAsync(proxies: proxies, keeper: keeper);
        _hosts.Add(host);
        return host;
    }

    private static Task<HttpResponseMessage> RestoreAsync(StudioHost target, byte[] copy, byte[] snapshot) =>
        StudioHost.PostAsync(target.NewClient(), "/api/first-start/restore", FirstStartCopies.Body(copy, FirstStartCopies.CopyPassword, snapshot, null));

    private static async Task<string> CodeOfAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString()!;

    private static async Task AssertUntouchedAsync(StudioHost target, string? madeHere)
    {
        Assert.Equal(madeHere, target.Seal.KeyId);
        Assert.False(target.Service<InstallationSnapshot>().IsPending);
        Assert.False(Directory.Exists(Path.Combine(target.Data, "set-aside")));
        Assert.True(target.Service<SetupGate>().IsOpen);
        Assert.Empty(await target.Audit.FindAsync(new AuditQuery(), Ct));
    }

    // The process is asked to stop once the answer has gone, which the
    // client may see before the server has finished sending it.
    private static async Task AssertAskedToStartAgainAsync(StudioHost target)
    {
        StartAgain startAgain = target.Service<StartAgain>();
        for (int attempt = 0; attempt < 50 && !startAgain.Asked; attempt++)
        {
            await Task.Delay(100, Ct);
        }

        Assert.True(startAgain.Asked);
    }

    private static async Task RestartAsync(StudioHost target)
    {
        RestoreOutcome outcome = await SnapshotRestore.ApplyPendingAsync(
            new SnapshotPlace(target.Data, target.Stations, target.Protocols, target.Seal),
            () => new AuditLog(Path.Combine(target.Data, "audit-after"), target.Seal, TimeProvider.System),
            new RestoredSlots(On: false, _ => () => { }),
            TimeProvider.System,
            Ct);
        Assert.Equal(RestoreOutcome.Restored, outcome);
    }

    // Protects the first key, as the first start makes it, and refuses every
    // one after, as a keeper failing at the wrong moment would.
    private sealed class ProtectsOnce : IDataKeyKeeper
    {
        private int _protected;

        public byte[] Protect(byte[] key) =>
            Interlocked.Increment(ref _protected) == 1 ? [.. key] : throw new System.Security.Cryptography.CryptographicException("The keeper refused.");

        public byte[] Unprotect(byte[] protectedKey) => [.. protectedKey];
    }
}
