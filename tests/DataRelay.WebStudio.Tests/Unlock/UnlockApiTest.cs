using System.Net;
using System.Text.Json;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Hosting;
using DataRelay.WebStudio.KeyCopy;
using DataRelay.WebStudio.Tests.Access;
using DataRelay.WebStudio.Tests.Common;
using DataRelay.WebStudio.Tests.Commands;
using DataRelay.WebStudio.Tests.Hosting;
using DataRelay.WebStudio.Tests.StartOver;
using DataRelay.WebStudio.Unlock;
using Microsoft.AspNetCore.Builder;
using Xunit;

namespace DataRelay.WebStudio.Tests.Unlock;

public sealed class UnlockApiTest : IAsyncDisposable
{
    private const string CopyPassword = "Forno linea 3: pressa ferma!";

    private static readonly KeySlots Slots = CheapHashing.KeySlots;
    private static readonly Secret Password = new("Mario's own long password");

    private readonly LostKeyFolder _folder = new();
    private readonly ManualClock _clock = new();
    private WebApplication? _app;
    private AuditLog? _audit;
    private KeyUnlock? _unlock;
    private HttpClient? _client;
    private byte[] _key = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // While the key is locked the page is told so, with where the code for a
    // key copy lies, and nothing else: no account (user null), no first start
    // (setupRequired false), no lost key. Without it the page would offer to
    // create a first account or to start over on a key that only waits for a
    // password.
    [Fact]
    public async Task WhileLocked_ThePageIsToldSo()
    {
        await StartAsync();

        string answer = await _client!.GetStringAsync("/api/access", Ct);

        Assert.StartsWith("{\"setupRequired\":false,\"user\":null,\"locked\":{\"shutForSeconds\":null", answer, StringComparison.Ordinal);
        Assert.Contains(System.Text.Json.JsonSerializer.Serialize(_folder.Code.Location), answer, StringComparison.Ordinal);
        Assert.DoesNotContain("lostKey", answer, StringComparison.Ordinal);
    }

    // Unlocking needs the studio's header, then, with the code, an
    // administrator's name and password: a wrong password and a name with no
    // slot get the same refusal, word for word, and leave the key locked; the right pair
    // answers 200 and the start is told who and from the page; a further
    // answer is told the key is unlocked already. The same words keep the
    // page from telling which names have a slot.
    [Fact]
    public async Task Unlocking_NeedsTheHeader_ThenTheRightNameAndPassword()
    {
        await StartAsync();
        HttpClient client = _client!;

        Assert.Equal(HttpStatusCode.Forbidden, (await UnlockAsync(client, "Mario", Password.Reveal(), header: false)).StatusCode);
        HttpResponseMessage wrong = await UnlockAsync(client, "Mario", "wrong password");
        HttpResponseMessage nobody = await UnlockAsync(client, "Nobody", Password.Reveal());
        Assert.Equal(HttpStatusCode.Forbidden, wrong.StatusCode);
        Assert.Equal(await wrong.Content.ReadAsStringAsync(Ct), await nobody.Content.ReadAsStringAsync(Ct));
        Assert.Contains("unlock.refused", await wrong.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.False(_unlock!.Done.IsCompleted);

        Assert.Equal(HttpStatusCode.OK, (await UnlockAsync(client, "Mario", Password.Reveal())).StatusCode);

        Assert.Equal(new Unlocked.ByPassword("Mario", UnlockWay.Page, 2), await _unlock.Done);
        HttpResponseMessage again = await UnlockAsync(client, "Mario", Password.Reveal());
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Contains("unlock.alreadyUnlocked", await again.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    // An unlock with no password, or an empty one, is refused as a wrong
    // password is, word for word, and counted as one: four more wrong answers
    // after it shut the door. Tried with a password missing from the body and
    // with an empty one. Taken as a password, the empty text is refused by
    // Secret and the page gets a 500 with no reason, which also tells an
    // empty field from a wrong password.
    [Fact]
    public async Task AMissingPassword_IsRefusedAsAWrongOne()
    {
        await StartAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/unlock") { Content = JsonContent.Create(new { code = await CodeAsync(), name = "Mario" }) };

        HttpResponseMessage missing = await _client!.SendAsync(request, Ct);
        HttpResponseMessage empty = await UnlockAsync(_client!, "Mario", "");
        HttpResponseMessage wrong = await UnlockAsync(_client!, "Mario", "wrong password");
        string refused = await wrong.Content.ReadAsStringAsync(Ct);
        await UnlockAsync(_client!, "Mario", "wrong password");
        await UnlockAsync(_client!, "Mario", "wrong password");

        Assert.Equal((HttpStatusCode.Forbidden, refused), (missing.StatusCode, await missing.Content.ReadAsStringAsync(Ct)));
        Assert.Equal((HttpStatusCode.Forbidden, refused), (empty.StatusCode, await empty.Content.ReadAsStringAsync(Ct)));
        Assert.Equal(HttpStatusCode.TooManyRequests, (await UnlockAsync(_client!, "Mario", Password.Reveal())).StatusCode);
        Assert.False(_unlock!.Done.IsCompleted);
    }

    // A shut door answers 429 with the seconds left, rounded up, both in its
    // body and in Retry-After. Tried at once after five wrong answers (60)
    // and with 30.5 seconds left (31). Rounded down, a client would come
    // back just before the door opens and be shut out again; without the
    // header, only the page would know how long to wait.
    [Fact]
    public async Task AShutDoor_SaysHowLongToWait()
    {
        await StartAsync();
        for (int attempt = 0; attempt < KeyUnlock.AllowedFailures; attempt++)
        {
            await UnlockAsync(_client!, "Mario", "wrong password");
        }

        Assert.Equal((HttpStatusCode.TooManyRequests, 60, 60), await ShutAnswerAsync());
        _clock.Advance(TimeSpan.FromSeconds(29.5));
        Assert.Equal((HttpStatusCode.TooManyRequests, 31, 31), await ShutAnswerAsync());
    }

    // On the page, an unlock without the code from the data folder, or with
    // another, is refused before any password is tried, and is not counted:
    // however many come, the door stays open, and the code with the right
    // name and password unlocks with no wrong answer before it. Tried with
    // the right password and a wrong one, no code and a wrong code, more
    // times than the door allows. Without it any account of this computer
    // could guess administrators' passwords on the page, and with a wrong
    // one every few minutes keep the key locked for good.
    [Fact]
    public async Task WithoutTheCode_ThePageTriesNoPassword()
    {
        await StartAsync();

        for (int attempt = 0; attempt <= KeyUnlock.AllowedFailures; attempt++)
        {
            foreach (string password in new[] { Password.Reveal(), "wrong password" })
            {
                HttpResponseMessage refused = await UnlockAsync(_client!, "Mario", password, code: attempt % 2 == 0 ? "" : "AAAAA-AAAAA");
                Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
                Assert.Contains("lostKey.wrongCode", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
            }
        }

        Assert.Null(_unlock!.ShutFor());
        Assert.Equal(HttpStatusCode.OK, (await UnlockAsync(_client!, "Mario", Password.Reveal())).StatusCode);
        Assert.Equal(new Unlocked.ByPassword("Mario", UnlockWay.Page, 0), await _unlock.Done);
    }

    // A request a proxy marked as forwarded is refused before anything is
    // read, the right password included. The page would otherwise be a
    // place to guess administrators' passwords from the network.
    [Fact]
    public async Task AForwardedRequest_IsRefused()
    {
        await StartAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/unlock") { Content = JsonContent.Create(new { code = await CodeAsync(), name = "Mario", password = Password.Reveal() }) };
        request.Headers.Add("X-Forwarded-For", "203.0.113.7");

        HttpResponseMessage refused = await _client!.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.False(_unlock!.Done.IsCompleted);
    }

    // Where whoever installs let the key's pages answer the network, a
    // request from another computer reaches the page over HTTPS, where a wrong
    // password is refused as anywhere else and the right one unlocks, while
    // that port never answers plain HTTP. Kept to this computer there, a
    // container's plant would stay stopped with nobody able to reach the page;
    // in plain HTTP, the password would cross the network in clear.
    [Fact]
    public async Task OnTheNetwork_ThePageAnswersOverHttps_AndThePasswordHolds()
    {
        using var network = new KeyPageNetwork();
        WebApplication app = await StartAsync(network.Endpoint);
        HttpClient remote = network.HttpsClient(app);
        remote.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.7");

        await Assert.ThrowsAsync<HttpRequestException>(() => network.PlainClient(app).GetAsync("/api/access", Ct));
        HttpResponseMessage wrong = await UnlockAsync(remote, "Mario", "not the password");
        Assert.Contains("unlock.refused", await wrong.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.False(_unlock!.Done.IsCompleted);

        Assert.Equal(HttpStatusCode.OK, (await UnlockAsync(remote, "Mario", Password.Reveal())).StatusCode);
        Assert.True(_unlock.Done.IsCompleted);
    }

    // Whoever forgot every password puts the key back from a key copy, with
    // the code from the data folder: the key goes back under the system's
    // protection, what was kept opens, the log records the copy put back,
    // and the start goes on with no name. Refused there, a forgotten
    // password would leave only starting over, which loses every station.
    [Fact]
    public async Task AKeyCopy_PutsTheKeyBack_AndTheStartGoesOn()
    {
        await StartAsync();

        HttpResponseMessage done = await PutTheCopyBackAsync();

        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        Assert.Equal(new Unlocked.ByKeyCopy(), await _unlock!.Done);
        Assert.False(KeySlots.Carries(await File.ReadAllBytesAsync(_folder.KeyFile, Ct)));
        DataSeal reopened = _folder.Seal();
        Assert.Equal(SealedState.Sealed, StationFile.SealedIn(_folder.Stations, reopened).Open("line1").State);
        Assert.Equal(AuditAction.DataKeyRestored, Assert.Single(await _audit!.FindAsync(new AuditQuery(), Ct)).Action);
        Assert.False(Directory.Exists(_folder.SetAside));
    }

    // From a terminal, DataRelay key-copy restore puts the key back on a
    // locked start through this page's route, with the copy and its password
    // alone: over the local channel no code is asked, since only those who
    // can read its file reach the channel. The start goes on as after a
    // password; sent to the route for a lost key, the copy would be refused
    // and the start would wait on.
    [Fact]
    public async Task FromATerminal_AKeyCopy_PutsTheLockedKeyBack()
    {
        await StartAsync();
        string copy = Path.Combine(_folder.Data, "line3.drkey");
        await File.WriteAllBytesAsync(copy, new KeyCopyFile(CheapHashing.ForKeyCopy).Write(_key, new Secret(CopyPassword)), Ct);

        CommandRun.Run done = await CommandRun.RunAsync(LocalChannel.Of(_folder.Data).Address, ["key-copy", "restore", copy], CopyPassword);

        Assert.True(done.Exit == ExitCode.Done, done.Error);
        Assert.Contains("DataRelay is starting", done.Out, StringComparison.Ordinal);
        Assert.Equal(new Unlocked.ByKeyCopy(), await _unlock!.Done);
        Assert.Equal(AuditActor.Terminal, Assert.Single(await _audit!.FindAsync(new AuditQuery(), Ct)).Actor.Via);
    }

    // A copy put back while the audit log cannot record it is answered as
    // done, and the start is told the entry may be missing, so that it tries
    // to write it once more. Told otherwise, the start would write nothing
    // and the log would never hold the key put back.
    [Fact]
    public async Task ACopyPutBackUnrecorded_LeavesTheEntryToTheStart()
    {
        await StartAsync();
        await File.WriteAllTextAsync(Path.Combine(_folder.Data, "audit"), "a file where the log's folder should be", Ct);

        HttpResponseMessage done = await PutTheCopyBackAsync();

        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        Assert.Equal(new Unlocked.ByKeyCopyUnrecorded(), await _unlock!.Done);
    }

    // A copy refused because the key is back already, put there by a restore
    // whose own answer is still to come, lets the start go on told that the
    // entry may be missing. Tried with the key back on disk and nothing in
    // the log. Told the entry was written, the start would write none, and a
    // stop before the other answer would leave the change in no log.
    [Fact]
    public async Task ACopyRefusedWhileTheKeyIsBack_LeavesTheEntryToTheStart()
    {
        await StartAsync();
        await File.WriteAllBytesAsync(_folder.KeyFile, _key, Ct);

        HttpResponseMessage refused = await PutTheCopyBackAsync();

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(new Unlocked.ByKeyCopyUnrecorded(), await _unlock!.Done.WaitAsync(TimeSpan.FromSeconds(10), Ct));
    }

    // While the key is locked, whatever JSON the bodies of unlocking and of
    // putting a key copy back hold, edited from ones that would succeed, the
    // page answers below 500 or with a refusal naming the fault it met, never
    // with an exception nobody answered: the person at the page is the one to
    // fix the request, and a bare 500 would not say what. Unlocking is tried
    // first: a copy put back unlocks the key, after which every unlock gets
    // the same answer, while the door wrong answers shut does not hold a copy
    // back.
    [Fact]
    public async Task WhileLocked_AnyBody_IsAnsweredOrRefusedWithAReason()
    {
        await StartAsync();
        string code = await File.ReadAllTextAsync(_folder.Code.Location, Ct);
        string file = Convert.ToBase64String(new KeyCopyFile(CheapHashing.ForKeyCopy).Write(_key, new Secret(CopyPassword)));

        string? unlocked = await BodyFuzz.FailureAsync(_client!, HttpMethod.Post, "/api/unlock", JsonSerializer.Serialize(new { code, name = "Mario", password = Password.Reveal() }), Ct);
        string? putBack = await BodyFuzz.FailureAsync(_client!, HttpMethod.Post, "/api/unlock/restore", JsonSerializer.Serialize(new { code, file, password = CopyPassword }), Ct);

        Assert.True(unlocked is null, unlocked);
        Assert.True(putBack is null, putBack);
    }

    // The copy of this test's key, put back with the code the page wrote.
    private async Task<HttpResponseMessage> PutTheCopyBackAsync()
    {
        byte[] copy = new KeyCopyFile(CheapHashing.ForKeyCopy).Write(_key, new Secret(CopyPassword));
        string code = await File.ReadAllTextAsync(_folder.Code.Location, Ct);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/unlock/restore")
        {
            Content = JsonContent.Create(new { code, file = Convert.ToBase64String(copy), password = CopyPassword })
        };
        return await _client!.SendAsync(request, Ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }

        _client?.Dispose();
        _audit?.Dispose();
        _unlock?.Dispose();
        _folder.Dispose();
    }

    // The folder's station, credential and accounts kept under a key then
    // put under Mario's password, and the locked page of a start that holds
    // nothing yet.
    private async Task<WebApplication> StartAsync(HttpsEndpoint? network = null)
    {
        DataSeal working = _folder.Seal(new SlotKeeper(new PlainKeyKeeper()));
        StationFile.SealedIn(_folder.Stations, working).Write("line1", [1]);
        new SealedSecrets(_folder.Secrets, working).Save("PlantDb", TestCredential.Of("Server=sql01"));
        AccessSetup.FolderIn(_folder.Data, working).Write("users", [1]);
        _key = working.KeyForCopy();
        working.Rekeep(key => Slots.Put(null, key, "Mario", Password));
        _folder.Code.WriteNew();

        var keeper = new SlotKeeper(new PlainKeyKeeper());
        DataSeal seal = _folder.Seal(keeper);
        _unlock = new KeyUnlock(seal, keeper, Slots, _clock);
        _audit = new AuditLog(Path.Combine(_folder.Data, "audit"), seal, TimeProvider.System);
        _app = StudioApp.BuildLocked(
            _unlock, StudioSeal.KeptIn(_folder.Stations, _folder.Secrets, _folder.Data, seal), _audit, _folder.Data, new Listening(LocalChannel.Of(_folder.Data), "http://127.0.0.1:0", network), CheapHashing.ForKeyCopy);
        await _app.StartAsync(Ct);
        _client = new HttpClient { BaseAddress = new Uri(_app.Urls.Single(url => url.StartsWith("http://127.0.0.1:", StringComparison.Ordinal))) };
        _client.DefaultRequestHeaders.Add(StudioRequestsOnly.Header, "1");
        return _app;
    }

    private async Task<(HttpStatusCode Status, int? RetryAfter, int Seconds)> ShutAnswerAsync()
    {
        HttpResponseMessage shut = await UnlockAsync(_client!, "Mario", Password.Reveal());
        System.Text.Json.JsonElement body = await shut.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(Ct);
        return (shut.StatusCode, (int?)shut.Headers.RetryAfter?.Delta?.TotalSeconds, body.GetProperty("values").GetProperty("seconds").GetInt32());
    }

    private Task<string> CodeAsync() => File.ReadAllTextAsync(_folder.Code.Location, Ct);

    // With the code the page wrote, unless another is given.
    private async Task<HttpResponseMessage> UnlockAsync(HttpClient client, string name, string password, bool header = true, string? code = null)
    {
        code ??= await CodeAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/unlock") { Content = JsonContent.Create(new { code, name, password }) };
        if (header)
        {
            return await client.SendAsync(request, Ct);
        }

        using var withoutIt = new HttpClient { BaseAddress = client.BaseAddress };
        return await withoutIt.SendAsync(request, Ct);
    }
}
