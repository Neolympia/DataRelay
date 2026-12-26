using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Hosting;
using DataRelay.Engine.Secrets;
using DataRelay.Protocols.OpcUa;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Hosting;
using DataRelay.WebStudio.KeyCopy;
using DataRelay.WebStudio.StartOver;
using DataRelay.WebStudio.Tests.Access;
using DataRelay.WebStudio.Tests.Commands;
using DataRelay.WebStudio.Tests.Common;
using DataRelay.WebStudio.Tests.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DataRelay.WebStudio.Tests.StartOver;

public sealed class LostKeyApiTest : IAsyncDisposable
{
    private readonly LostKeyFolder _folder = new();
    private readonly List<IAsyncDisposable> _started = [];
    private AuditLog? _audit;
    private HttpClient? _client;

    private const string CopyPassword = "Forno linea 3: pressa ferma!";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string OpcUaFolder => Path.Combine(_folder.Data, "protocols", "opcUa");

    // While the key will not open, the page is told so and what can be done:
    // whether the key is lost or only out of reach, the key's file and the
    // account that has to read it, that what protects the key is within reach,
    // the file holding the start-over code, and where what is set aside would
    // go and for how long. Tried with altered bytes, then a folder in the
    // file's place. The page has nothing else to go on: no account can be read,
    // so nobody can sign in to be told anything, and no first start is offered:
    // setupRequired is false and user is null.
    [Fact]
    public async Task WhileTheKeyWillNotOpen_ThePageIsToldWhatCanBeDone()
    {
        _folder.KeepThenLose();
        await StartAsync(_folder.Seal());
        HttpClient client = _client!;

        LostKeyView lost = (await client.GetFromJsonAsync<Answer>("/api/access", Ct))!.LostKey;
        Assert.StartsWith("{\"setupRequired\":false,\"user\":null,", await client.GetStringAsync("/api/access", Ct), StringComparison.Ordinal);
        File.Delete(_folder.KeyFile);
        Directory.CreateDirectory(_folder.KeyFile);
        LostKeyView outOfReach = (await client.GetFromJsonAsync<Answer>("/api/access", Ct))!.LostKey;

        var expected = new LostKeyView(true, false, null, _folder.KeyFile, LostKey.RunningAs, _folder.Code.Location, _folder.SetAside, 90);
        Assert.Equal(expected, lost);
        Assert.Equal(expected with { OutOfReach = true }, outOfReach);
    }

    // While the key will not open, every answer of the API forbids browsers
    // and proxies to keep it (Cache-Control: no-store), refusals included.
    // Tried with what the page is told and with starting over refused for
    // want of the studio's header. The answers name the key's file, the
    // account that reads it and where the code lies, which a shared
    // computer's cache would hand to the next person.
    [Fact]
    public async Task WhileTheKeyWillNotOpen_NoAnswerIsKept()
    {
        _folder.KeepThenLose();
        await StartAsync(_folder.Seal());
        HttpClient client = _client!;

        HttpResponseMessage told = await client.GetAsync("/api/access", Ct);
        HttpResponseMessage refused = await StartOverAsync(client, "ABCDE-FGHJK", header: false);

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.True(told.Headers.CacheControl?.NoStore);
        Assert.True(refused.Headers.CacheControl?.NoStore);
    }

    // Starting over needs the studio's header and the code now in the file:
    // without the header, or with a wrong code, nothing moves and nothing is
    // recorded. With both, everything kept and the key are set aside, the code
    // file goes, the log records it as done with the code from where the
    // request came, as the first entry of a chain under a new key, and the
    // page is then told nothing is lost any more. Anyone
    // at the computer reaches this port, and starting over hands the first
    // account to whoever creates it.
    [Fact]
    public async Task StartingOver_NeedsTheHeaderAndTheCode()
    {
        _folder.KeepThenLose();
        await StartAsync(_folder.Seal());
        HttpClient client = _client!;
        string code = await File.ReadAllTextAsync(_folder.Code.Location, Ct);

        Assert.Equal(HttpStatusCode.Forbidden, (await StartOverAsync(client, code, header: false)).StatusCode);
        HttpResponseMessage wrong = await StartOverAsync(client, "ABCDE-FGHJK");
        Assert.Equal(HttpStatusCode.Forbidden, wrong.StatusCode);
        Assert.Contains("lostKey.wrongCode", await wrong.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.True(_folder.AllInPlace());
        Assert.Empty(await _audit!.FindAsync(new AuditQuery(), Ct));

        Assert.Equal(HttpStatusCode.OK, (await StartOverAsync(client, code)).StatusCode);

        Assert.True(_folder.NoneLeft());
        Assert.False(File.Exists(_folder.Code.Location));
        string place = Assert.Single(Directory.GetDirectories(_folder.SetAside));
        AuditEntry entry = Assert.Single(await _audit!.FindAsync(new AuditQuery(), Ct));
        Assert.Equal(AuditAction.StartedOver, entry.Action);
        Assert.Equal(1, entry.Sequence);
        Assert.Equal(new AuditActor(null, AuditActor.StartOverCode, "127.0.0.1"), entry.Actor);
        Assert.Equal(place, entry.Detail);
        Assert.False((await client.GetFromJsonAsync<Answer>("/api/access", Ct))!.LostKey.Lost);
    }

    // While the key will not open, a body that does not read as JSON is
    // refused with 400 and request.invalid naming it, as on the studio's
    // routes, and nothing moves. The framework alone answers 400 with no
    // body, and neither the page nor the terminal could say what was wrong.
    [Fact]
    public async Task WhileTheKeyWillNotOpen_ABodyThatWillNotBind_IsRefusedByItsName()
    {
        _folder.KeepThenLose();
        await StartAsync(_folder.Seal());
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/lost-key/start-over") { Content = new StringContent("not json", Encoding.UTF8, "application/json") };

        HttpResponseMessage response = await _client!.SendAsync(request, Ct);
        JsonElement refusal = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("request.invalid", refusal.GetProperty("code").GetString());
        Assert.Equal("body", refusal.GetProperty("values").GetProperty("parameter").GetString());
        Assert.True(_folder.AllInPlace());
    }

    // While the key will not open, whatever JSON the bodies of putting the key
    // back and of starting over hold, edited from ones with the right code,
    // the page answers below 500 or with a refusal naming the fault it met,
    // never with an exception nobody answered: the person at the page is the
    // one to fix the request, and a bare 500 would not say what. Putting back
    // is tried first, with a key copy that opens but holds another key, since
    // a start over leaves no key to put back.
    [Fact]
    public async Task WhileTheKeyWillNotOpen_AnyBody_IsAnsweredOrRefusedWithAReason()
    {
        _folder.KeepThenLose();
        await StartAsync(_folder.Seal());
        string code = await File.ReadAllTextAsync(_folder.Code.Location, Ct);
        string file = Convert.ToBase64String(Copy(RandomNumberGenerator.GetBytes(32)));

        string? putBack = await BodyFuzz.FailureAsync(_client!, HttpMethod.Post, "/api/lost-key/restore", JsonSerializer.Serialize(new { code, file, password = CopyPassword }), Ct);
        string? startedOver = await BodyFuzz.FailureAsync(_client!, HttpMethod.Post, "/api/lost-key/start-over", JsonSerializer.Serialize(new { code }), Ct);

        Assert.True(putBack is null, putBack);
        Assert.True(startedOver is null, startedOver);
    }

    // A key that opens again before anybody starts over is not set aside, even
    // with the right code: the page is told nothing is lost, and the request is
    // refused with a code it translates. The fault may have been a folder out of
    // reach for a while, and starting over then would lose everything for
    // nothing.
    [Fact]
    public async Task AKeyThatOpensAgain_IsNotStartedOver()
    {
        byte[] working = _folder.KeepThenLose();
        await StartAsync(_folder.Seal());
        HttpClient client = _client!;
        string code = await File.ReadAllTextAsync(_folder.Code.Location, Ct);
        await File.WriteAllBytesAsync(_folder.KeyFile, working, Ct);

        HttpResponseMessage refused = await StartOverAsync(client, code);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("lostKey.notLost", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.True(_folder.AllInPlace());
        Assert.False((await client.GetFromJsonAsync<Answer>("/api/access", Ct))!.LostKey.Lost);
    }

    // While the key handed over to protect the data key is not there, the
    // page is told why, and starting over is refused with a code it
    // translates, nothing moved and nothing recorded. The key is not lost,
    // only out of reach until it is handed over again; and a new key could
    // not be protected anyway.
    [Fact]
    public async Task WithTheHandedOverKeyMissing_NothingIsStartedOver()
    {
        _folder.KeepThenLose();
        string handed = Directory.CreateDirectory(Path.Combine(_folder.Data, "handed")).FullName;
        await StartAsync(_folder.Seal(new HandedOverKeyKeeper(handed)));
        HttpClient client = _client!;

        HttpResponseMessage refused = await StartOverAsync(client, await File.ReadAllTextAsync(_folder.Code.Location, Ct));

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("lostKey.handOverAgain", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.NotNull((await client.GetFromJsonAsync<Answer>("/api/access", Ct))!.LostKey.KeeperUnreachable);
        Assert.True(_folder.AllInPlace());
        Assert.Empty(await _audit!.FindAsync(new AuditQuery(), Ct));
    }

    // A request a proxy marked as forwarded is refused, the page as well as
    // starting over: tried with X-Forwarded-For and with Forwarded. A proxy on this
    // computer would otherwise carry the page, and the data folder's paths it
    // names, to the network, where nothing is meant to answer meanwhile.
    [Theory]
    [InlineData("X-Forwarded-For", "192.0.2.7")]
    [InlineData("Forwarded", "for=192.0.2.7")]
    public async Task WhatCameThroughAProxy_IsRefused(string header, string value)
    {
        _folder.KeepThenLose();
        await StartAsync(_folder.Seal());
        HttpClient client = _client!;
        string code = await File.ReadAllTextAsync(_folder.Code.Location, Ct);

        using var page = new HttpRequestMessage(HttpMethod.Get, "/api/access");
        page.Headers.Add(header, value);
        using var startOver = new HttpRequestMessage(HttpMethod.Post, "/api/lost-key/start-over") { Content = JsonContent.Create(new { code }) };
        startOver.Headers.Add(header, value);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(page, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(startOver, Ct)).StatusCode);
        Assert.True(_folder.AllInPlace());
    }

    // Where whoever installs let the key's pages answer the network, a
    // request from another computer reaches the page over HTTPS and starts
    // over with the code alone, a wrong code still refused and recorded
    // nowhere, while that port never answers plain HTTP. Kept to this
    // computer there, a container's page could not be reached by anybody;
    // in plain HTTP, the code would cross the network in clear.
    [Fact]
    public async Task OnTheNetwork_ThePageAnswersOverHttps_AndTheCodeHolds()
    {
        _folder.KeepThenLose();
        using var network = new KeyPageNetwork();
        WebApplication app = await StartAsync(_folder.Seal(), network.Endpoint);
        HttpClient remote = network.HttpsClient(app);
        remote.DefaultRequestHeaders.Add("X-Forwarded-For", "192.0.2.7");
        string code = await File.ReadAllTextAsync(_folder.Code.Location, Ct);

        await Assert.ThrowsAsync<HttpRequestException>(() => network.PlainClient(app).GetAsync("/api/access", Ct));
        Assert.True((await remote.GetFromJsonAsync<Answer>("/api/access", Ct))!.LostKey.Lost);
        HttpResponseMessage wrong = await StartOverAsync(remote, "ABCDE-FGHJK");
        Assert.Contains("lostKey.wrongCode", await wrong.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.True(_folder.AllInPlace());
        Assert.Empty(await _audit!.FindAsync(new AuditQuery(), Ct));

        Assert.Equal(HttpStatusCode.OK, (await StartOverAsync(remote, code)).StatusCode);

        Assert.True(_folder.NoneLeft());
        Assert.Equal(AuditAction.StartedOver, Assert.Single(await _audit!.FindAsync(new AuditQuery(), Ct)).Action);
    }

    // With the key's pages on the network, the local port still answers plain
    // HTTP only to this computer: a request sent to another site's name, or
    // passed on by a proxy that served its client in plain HTTP or that nobody
    // declared, is refused, the page included, while a trusted proxy serving
    // HTTPS passes. Risk: a page of another site that points its own name here
    // answered as if it were ours, or the code typed in clear.
    [Theory]
    [InlineData("Host", "rebound.example", null, false)]
    [InlineData("X-Forwarded-For", "192.0.2.7", null, false)]
    [InlineData("X-Forwarded-For", "192.0.2.7", "http", true)]
    [InlineData("X-Forwarded-For", "192.0.2.7", "https", false)]
    public async Task OnTheNetwork_PlainHttpFromOutside_IsRefused(string header, string value, string? scheme, bool trusted)
    {
        _folder.KeepThenLose();
        using var network = new KeyPageNetwork();
        await StartAsync(_folder.Seal(), network.Endpoint, trusted ? TrustedLoopback() : null);

        Assert.Equal(HttpStatusCode.Forbidden, await PageAsync(header, value, scheme));
        Assert.Equal(HttpStatusCode.OK, (await _client!.GetAsync("/api/access", Ct)).StatusCode);
    }

    // A trusted proxy that serves its clients over HTTPS reaches the key's
    // pages when they are on the network. Risk: a plant behind a proxy whose
    // key nobody can unlock or put back from there.
    [Fact]
    public async Task OnTheNetwork_ATrustedProxyServingHttps_Passes()
    {
        _folder.KeepThenLose();
        using var network = new KeyPageNetwork();
        await StartAsync(_folder.Seal(), network.Endpoint, TrustedLoopback());

        Assert.Equal(HttpStatusCode.OK, await PageAsync("X-Forwarded-For", "192.0.2.7", "https"));
    }

    // Putting the key back needs the code now in the file, and the code is
    // checked first: with a wrong one, an unreadable file is refused as a
    // wrong code, not as a damaged file, and nothing changes or is recorded.
    // With the code, the key copy and its password, the station, the
    // credential and the accounts open again, the old key is set aside with
    // its bytes, the code file goes, the log records it with the code from
    // where the request came, the page is told nothing is lost, and the copy
    // counts as the last one made, naming the key now in use. Read before the
    // code, the page would let anyone at the computer try passwords on a
    // stolen copy.
    [Fact]
    public async Task PuttingTheKeyBack_NeedsTheCode_AndBringsEverythingBack()
    {
        byte[] working = _folder.KeepThenLose();
        byte[] copy = Copy(working);
        await StartAsync(_folder.Seal());
        HttpClient client = _client!;
        string code = await File.ReadAllTextAsync(_folder.Code.Location, Ct);

        HttpResponseMessage wrong = await RestoreAsync(client, "ABCDE-FGHJK", [1, 2, 3], CopyPassword);
        Assert.Equal(HttpStatusCode.Forbidden, wrong.StatusCode);
        Assert.Contains("lostKey.wrongCode", await wrong.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(_folder.KeyFile, Ct));
        Assert.Empty(await _audit!.FindAsync(new AuditQuery(), Ct));

        HttpResponseMessage done = await RestoreAsync(client, code, copy, CopyPassword);

        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        DataSeal reopened = _folder.Seal();
        Assert.Equal(SealedState.Sealed, StationFile.SealedIn(_folder.Stations, reopened).Open("line1").State);
        Assert.Equal("Server=sql01", new SealedSecrets(_folder.Secrets, reopened).Open("PlantDb").Value?.Connection.Reveal());
        Assert.Equal(SealedState.Sealed, AccessSetup.FolderIn(_folder.Data, reopened).Open("users").State);
        string place = Assert.Single(Directory.GetDirectories(_folder.SetAside));
        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(Path.Combine(place, "data.key"), Ct));
        Assert.False(File.Exists(_folder.Code.Location));
        AuditEntry entry = Assert.Single(await _audit!.FindAsync(new AuditQuery(), Ct));
        Assert.Equal(AuditAction.DataKeyRestored, entry.Action);
        Assert.Equal(new AuditActor(null, AuditActor.StartOverCode, "127.0.0.1"), entry.Actor);
        Assert.StartsWith(place, entry.Detail, StringComparison.Ordinal);
        Assert.False((await client.GetFromJsonAsync<Answer>("/api/access", Ct))!.LostKey.Lost);
        Assert.Equal(reopened.KeyId, LastKeyCopy.In(_folder.Data).Read()?.DataKey);
    }

    // Over the local channel no code is asked: DataRelay key-copy restore
    // puts the key back from a copy and its password alone, and DataRelay
    // start-over sets everything aside, each recorded as done from a
    // terminal on the channel, the system's account beside it, the put back
    // after the entries already in the log. The code is there because every
    // account at the computer reaches loopback; the channel opens only to
    // DataRelay's own account and the administrators, who can read the
    // code's file, so asking it there would prove nothing. Reading the
    // channel's account must leave the request acting as DataRelay's own:
    // acting as the client, it could not read the log it is to extend.
    [Fact]
    public async Task OverTheChannel_TheKeyIsPutBackAndStartedOver_WithoutTheCode()
    {
        byte[] working = _folder.KeepThenLose();
        string copy = Path.Combine(_folder.Data, "line3.drkey");
        await File.WriteAllBytesAsync(copy, Copy(working), Ct);
        await RecordedEarlierAsync(working);
        await StartAsync(_folder.Seal());
        ChannelAddress channel = LocalChannel.Of(_folder.Data).Address;

        CommandRun.Run putBack = await CommandRun.RunAsync(channel, ["key-copy", "restore", copy], CopyPassword);

        Assert.True(putBack.Exit == ExitCode.Done, putBack.Error);
        Assert.Equal(1, putBack.Asked);
        Assert.Contains("The key is back", putBack.Out, StringComparison.Ordinal);
        Assert.Equal(SealedState.Sealed, StationFile.SealedIn(_folder.Stations, _folder.Seal()).Open("line1").State);
        IReadOnlyList<AuditEntry> afterPutBack = await _audit!.FindAsync(new AuditQuery(), Ct);
        Assert.Equal(2, afterPutBack.Count);
        AssertFromTheChannel(afterPutBack.Single(entry => entry.Sequence == 2), AuditAction.DataKeyRestored);

        _folder.Lose();
        CommandRun.Run startedOver = await CommandRun.RunAsync(channel, ["start-over"]);

        Assert.True(startedOver.Exit == ExitCode.Done, startedOver.Error);
        Assert.Equal(0, startedOver.Asked);
        Assert.True(_folder.NoneLeft());
        AssertFromTheChannel(Assert.Single(await _audit!.FindAsync(new AuditQuery(), Ct)), AuditAction.StartedOver);
    }

    // A key copy put back from a terminal while the audit log cannot record
    // it exits 0, the folder the old key went into on the output and the
    // missing entry on the error stream. Failing, it would send whoever runs
    // it to put back again, or to start over, a key already back.
    [Fact]
    public async Task FromATerminal_ALogThatCannotRecord_DoesNotFailThePutBack()
    {
        string copy = Path.Combine(_folder.Data, "line3.drkey");
        await File.WriteAllBytesAsync(copy, Copy(_folder.KeepThenLose()), Ct);
        await StartAsync(_folder.Seal());
        await File.WriteAllTextAsync(AuditLog.DirectoryIn(_folder.Data), "a file where the log's folder should be", Ct);

        CommandRun.Run putBack = await CommandRun.RunAsync(LocalChannel.Of(_folder.Data).Address, ["key-copy", "restore", copy], CopyPassword);

        Assert.Equal(ExitCode.Done, putBack.Exit);
        Assert.Contains(Assert.Single(Directory.GetDirectories(_folder.SetAside)), putBack.Out, StringComparison.Ordinal);
        Assert.Contains("could not record", putBack.Error, StringComparison.Ordinal);
    }

    // A data folder copied from another computer comes back whole with its
    // key copy and the code: the station, the credential and the accounts
    // open, the audit log goes on after the other computer's entries and
    // still verifies, the PLC certificates trusted there are left in their
    // folder, and the engine's next start opens the keys it made there, under
    // the password drawn from the copy's key, with nothing set aside. Tried
    // with the other computer's key file and with none copied. Copying the
    // folder is the only way to keep the log's chain and the PLCs' trust,
    // which a restore that dropped either would lose for good.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFolderCopiedFromAnotherComputer_ComesBackWholeWithItsCopy(bool keyFileCopied)
    {
        byte[] working = _folder.KeepThenLose();
        if (!keyFileCopied)
        {
            File.Delete(_folder.KeyFile);
        }

        byte[] copy = Copy(working);
        string[] fingerprints = await OwnFingerprintsAsync(working);

        string trusted = Path.Combine(OpcUaFolder, "trusted", "certs", "plc.der");
        Directory.CreateDirectory(Path.GetDirectoryName(trusted)!);
        await File.WriteAllBytesAsync(trusted, PlcCertificate(), Ct);
        await RecordedEarlierAsync(working);

        HttpResponseMessage done = await StartThenRestoreAsync(copy);

        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        DataSeal reopened = _folder.Seal();
        Assert.Equal(SealedState.Sealed, StationFile.SealedIn(_folder.Stations, reopened).Open("line1").State);
        Assert.Equal("Server=sql01", new SealedSecrets(_folder.Secrets, reopened).Open("PlantDb").Value?.Connection.Reveal());
        Assert.Equal(SealedState.Sealed, AccessSetup.FolderIn(_folder.Data, reopened).Open("users").State);
        Assert.Equal(
            [AuditAction.DataKeyRestored, AuditAction.SignedIn],
            (await _audit!.FindAsync(new AuditQuery(), Ct)).Select(entry => entry.Action));
        Assert.True((await _audit!.VerifyAsync(Ct)).Intact);
        Assert.True(File.Exists(trusted));
        Assert.Equal(fingerprints, await OwnFingerprintsAsync(working));
        Assert.False(Directory.Exists(Path.Combine(OpcUaFolder, "set-aside")));
    }

    // A restore that put the key back is answered as done even when the code
    // file cannot be removed, held open by another program: the key opens,
    // the file is still there, and the log has no failure recorded. Only
    // Windows refuses to delete an open file, so only there can it be tried.
    // Answered as failed, it would send whoever reads the page to try again,
    // or to start over, with the key already back.
    [Fact]
    public async Task ACodeFileThatWillNotGo_DoesNotFailARestore()
    {
        Assert.SkipWhen(!OperatingSystem.IsWindows(), "Elsewhere an open file can be deleted.");
        byte[] working = _folder.KeepThenLose();
        byte[] copy = Copy(working);
        await StartAsync(_folder.Seal());
        string code = await File.ReadAllTextAsync(_folder.Code.Location, Ct);

        HttpResponseMessage done;
        await using (new FileStream(_folder.Code.Location, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            done = await RestoreAsync(_client!, code, copy, CopyPassword);
        }

        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        Assert.True(File.Exists(_folder.Code.Location));
        Assert.Equal(DataKeyState.Usable, _folder.Seal().KeyState);
        Assert.Equal([AuditAction.DataKeyRestored], (await _audit!.FindAsync(new AuditQuery(), Ct)).Select(entry => entry.Action));
    }

    // A start over that set everything aside is answered as done, and
    // recorded, even when the code file cannot be removed, held open by
    // another program: nothing is left under the lost key and the file is
    // still there, for the next start to remove. Only Windows refuses to
    // delete an open file, so only there can it be tried. Answered as failed,
    // it would leave the start over out of the log, and a second try would be
    // told the key is not lost, with nothing to do but remove the file by hand.
    [Fact]
    public async Task ACodeFileThatWillNotGo_DoesNotFailAStartOver()
    {
        Assert.SkipWhen(!OperatingSystem.IsWindows(), "Elsewhere an open file can be deleted.");
        _folder.KeepThenLose();
        await StartAsync(_folder.Seal());
        string code = await File.ReadAllTextAsync(_folder.Code.Location, Ct);

        HttpResponseMessage done;
        await using (new FileStream(_folder.Code.Location, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            done = await StartOverAsync(_client!, code);
        }

        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        Assert.True(_folder.NoneLeft());
        Assert.True(File.Exists(_folder.Code.Location));
        Assert.Equal([AuditAction.StartedOver], (await _audit!.FindAsync(new AuditQuery(), Ct)).Select(entry => entry.Action));
    }

    // A restore that put the key back is answered as done even when the
    // audit log cannot record it, with why it could not beside the folder the
    // old key went into: the key opens and the old one is set aside. Answered
    // as failed, it would send whoever reads the page to put back again, or
    // to start over, a key already back.
    [Fact]
    public async Task ALogThatCannotRecord_DoesNotFailARestore()
    {
        byte[] working = _folder.KeepThenLose();
        byte[] copy = Copy(working);
        string notAFolder = Path.Combine(_folder.Data, "audit");
        await File.WriteAllTextAsync(notAFolder, "a file where the log's folder should be", Ct);
        HttpResponseMessage done = await StartThenRestoreAsync(copy);

        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        KeyReplaced? putBack = await done.Content.ReadFromJsonAsync<KeyReplaced>(Ct);
        Assert.NotNull(putBack?.NotRecorded);
        Assert.Equal(Assert.Single(Directory.GetDirectories(_folder.SetAside)), putBack.SetAsideIn);
        Assert.Equal(DataKeyState.Usable, _folder.Seal().KeyState);
    }

    // Starting over that set everything aside is answered as done even when
    // the audit log cannot record it, with why it could not beside the folder
    // it all went into. Answered as failed, it would send whoever reads the
    // page to start over again over a folder already emptied.
    [Fact]
    public async Task ALogThatCannotRecord_DoesNotFailAStartOver()
    {
        _folder.KeepThenLose();
        // A folder where the month's file goes, for this month and, should the
        // test cross into it, the next: nothing to move aside, nothing written.
        foreach (DateTime month in new[] { DateTime.UtcNow, DateTime.UtcNow.AddMinutes(10) })
        {
            Directory.CreateDirectory(Path.Combine(AuditLog.DirectoryIn(_folder.Data), $"audit-{month.ToString("yyyy-MM", CultureInfo.InvariantCulture)}{DataSeal.Extension}"));
        }

        await StartAsync(_folder.Seal());
        string code = await File.ReadAllTextAsync(_folder.Code.Location, Ct);

        HttpResponseMessage done = await StartOverAsync(_client!, code);

        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        KeyReplaced? setAside = await done.Content.ReadFromJsonAsync<KeyReplaced>(Ct);
        Assert.NotNull(setAside?.NotRecorded);
        Assert.Equal(Assert.Single(Directory.GetDirectories(_folder.SetAside)), setAside.SetAsideIn);
        Assert.True(_folder.NoneLeft());
    }

    // A copy that cannot put the key back changes nothing: refused with a
    // code the page translates for a copy of another key, a wrong password,
    // a file that is no key copy (a snapshot under the same password) and
    // text that is not base64, with the key file as it was and nothing
    // recorded. Put in place, another key would lose for good everything
    // kept.
    [Fact]
    public async Task ACopyThatCannotPutTheKeyBack_ChangesNothing()
    {
        byte[] working = _folder.KeepThenLose();
        byte[] other = Copy(RandomNumberGenerator.GetBytes(DataSeal.KeySize));
        byte[] right = Copy(working);
        byte[] snapshot = CheapHashing.Snapshot.Write(working, new Secret(CopyPassword));
        await StartAsync(_folder.Seal());
        HttpClient client = _client!;
        string code = await File.ReadAllTextAsync(_folder.Code.Location, Ct);

        await AssertRefusedAsync(client, code, other, CopyPassword, "lostKey.otherKey");
        await AssertRefusedAsync(client, code, right, "not the password", "keyCopy.passwordMismatch");
        await AssertRefusedAsync(client, code, snapshot, CopyPassword, "keyCopy.damaged");
        using (var request = new HttpRequestMessage(HttpMethod.Post, "/api/lost-key/restore") { Content = JsonContent.Create(new { code, file = "not base64!", password = CopyPassword }) })
        {
            HttpResponseMessage refused = await client.SendAsync(request, Ct);
            Assert.Contains("keyCopy.damaged", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(_folder.KeyFile, Ct));
        Assert.True(File.Exists(_folder.Code.Location));
        Assert.Empty(await _audit!.FindAsync(new AuditQuery(), Ct));
    }

    // A restore whose body brings no file, or an empty one, is refused as a
    // damaged key copy, a bad request with its code, and changes nothing.
    // Risk: a request a client left the file out of answers a 500 instead of a
    // reason, or is read as a copy of nothing.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARestoreWithNoFile_IsRefusedAsDamaged(bool emptyFile)
    {
        _folder.KeepThenLose();
        await StartAsync(_folder.Seal());
        string code = await File.ReadAllTextAsync(_folder.Code.Location, Ct);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/lost-key/restore")
        {
            Content = JsonContent.Create(emptyFile ? new { code, file = string.Empty, password = CopyPassword } : (object)new { code, password = CopyPassword })
        };

        HttpResponseMessage refused = await _client!.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("keyCopy.damaged", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(_folder.KeyFile, Ct));
    }

    // A key copy is put back only while the key will not open or is locked:
    // with the key opening again and the right code, a restore is refused as
    // 409 lostKey.notLost before the copy is read, so even a file that is no
    // key copy is told as not lost and not as damaged, and nothing moves or is
    // recorded. A copy read first would let anyone at the computer try
    // passwords on a copy of a key that needs no putting back.
    [Fact]
    public async Task AKeyThatOpensAgain_IsNotPutBack_BeforeTheCopyIsRead()
    {
        byte[] working = _folder.KeepThenLose();
        await StartAsync(_folder.Seal());
        string code = await File.ReadAllTextAsync(_folder.Code.Location, Ct);
        await File.WriteAllBytesAsync(_folder.KeyFile, working, Ct);

        HttpResponseMessage refused = await RestoreAsync(_client!, code, [1, 2, 3], CopyPassword);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("lostKey.notLost", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.True(_folder.AllInPlace());
        Assert.Empty(await _audit!.FindAsync(new AuditQuery(), Ct));
    }

    // Without the right code a start over and a put back are refused for the
    // code, also while another holds the turn: they never reach it. Risk:
    // whoever lacks the code keeping the turn from the person who has it, by
    // asking over and over.
    [Fact]
    public async Task WithoutTheCode_NobodyReachesTheTurn()
    {
        byte[] working = _folder.KeepThenLose();
        WebApplication app = await StartAsync(_folder.Seal());
        using IDisposable? held = app.Services.GetRequiredService<LostKey>().TryTakeTurn();
        Assert.NotNull(held);

        HttpResponseMessage startOver = await StartOverAsync(_client!, "ABCDE-FGHJK");
        HttpResponseMessage putBack = await RestoreAsync(_client!, "ABCDE-FGHJK", Copy(working), CopyPassword);

        Assert.Contains("lostKey.wrongCode", await startOver.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Contains("lostKey.wrongCode", await putBack.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    // While one start over or put back holds the turn, another is refused as
    // 409 keyCopy.busy, the right code and a key that will not open
    // notwithstanding, and nothing moves; once the turn is let go the same
    // request goes through. Two at once would move the folders apart under
    // each other.
    [Fact]
    public async Task WhileATurnIsHeld_StartingOverAndPuttingBackAreBusy()
    {
        byte[] working = _folder.KeepThenLose();
        WebApplication app = await StartAsync(_folder.Seal());
        string code = await File.ReadAllTextAsync(_folder.Code.Location, Ct);
        LostKey lost = app.Services.GetRequiredService<LostKey>();

        IDisposable? held = lost.TryTakeTurn();
        Assert.NotNull(held);
        HttpResponseMessage startOver = await StartOverAsync(_client!, code);
        HttpResponseMessage putBack = await RestoreAsync(_client!, code, Copy(working), CopyPassword);
        held.Dispose();

        Assert.Equal(HttpStatusCode.Conflict, startOver.StatusCode);
        Assert.Contains("keyCopy.busy", await startOver.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Conflict, putBack.StatusCode);
        Assert.Contains("keyCopy.busy", await putBack.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.True(_folder.AllInPlace());
        Assert.Equal(HttpStatusCode.OK, (await StartOverAsync(_client!, code)).StatusCode);
    }

    // A restore body past KeyCopyEndpoints.MaxBodyBytes is refused before it
    // is read, with the key file as it was and nothing recorded: anyone at
    // the computer reaches this page, and a hostile upload must cost no more
    // than its size allows.
    [Fact]
    public async Task ABodyPastTheLimit_IsRefusedBeforeItIsRead()
    {
        _folder.KeepThenLose();
        await StartAsync(_folder.Seal());

        HttpResponseMessage refused = await RestoreAsync(_client!, "ABCDE-FGHJK", new byte[KeyCopyEndpoints.MaxBodyBytes], CopyPassword);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, refused.StatusCode);
        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(_folder.KeyFile, Ct));
        Assert.Empty(await _audit!.FindAsync(new AuditQuery(), Ct));
    }

    public async ValueTask DisposeAsync()
    {
        foreach (IAsyncDisposable started in _started)
        {
            await started.DisposeAsync();
        }

        _client?.Dispose();
        _audit?.Dispose();
        _folder.Dispose();
    }

    private async Task<WebApplication> StartAsync(DataSeal seal, HttpsEndpoint? network = null, TrustedProxies? proxies = null)
    {
        _audit = new AuditLog(Path.Combine(_folder.Data, "audit"), seal, TimeProvider.System);
        WebApplication app = StudioApp.BuildLostKey(
            seal, StudioSeal.KeptIn(_folder.Stations, _folder.Secrets, _folder.Data, seal), _audit, _folder.Data, new Listening(LocalChannel.Of(_folder.Data), "http://127.0.0.1:0", network), CheapHashing.ForKeyCopy, proxies);
        _started.Add(app);
        await app.StartAsync(Ct);
        _client = new HttpClient { BaseAddress = new Uri(app.Urls.Single(url => url.StartsWith("http://127.0.0.1:", StringComparison.Ordinal))) };
        _client.DefaultRequestHeaders.Add(StudioRequestsOnly.Header, "1");
        return app;
    }

    private static TrustedProxies TrustedLoopback() => TrustedProxies.Parse("127.0.0.1", out _)!;

    private async Task<HttpStatusCode> PageAsync(string header, string value, string? scheme)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/access");
        request.Headers.Add(header, value);
        if (scheme is not null)
        {
            request.Headers.Add("X-Forwarded-Proto", scheme);
        }

        return (await _client!.SendAsync(request, Ct)).StatusCode;
    }

    private static async Task<HttpResponseMessage> StartOverAsync(HttpClient client, string code, bool header = true)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/lost-key/start-over") { Content = JsonContent.Create(new { code }) };
        if (header)
        {
            return await client.SendAsync(request, Ct);
        }

        using var withoutIt = new HttpClient { BaseAddress = client.BaseAddress };
        return await withoutIt.SendAsync(request, Ct);
    }

    // An entry written while the key still worked, as on the other computer:
    // a seal over a folder holding the working key stands for that time.
    private async Task RecordedEarlierAsync(byte[] working)
    {
        string earlier = Directory.CreateTempSubdirectory("datarelay-earlier-key-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(earlier, "secrets"));
            await File.WriteAllBytesAsync(Path.Combine(earlier, "secrets", "data.key"), working, Ct);
            using var before = new AuditLog(Path.Combine(_folder.Data, "audit"), TestSeal.In(earlier), TimeProvider.System);
            await before.RecordAsync(new AuditRecord(AuditAction.SignedIn, new AuditActor("mario", "session", null)), Ct);
        }
        finally
        {
            Directory.Delete(earlier, recursive: true);
        }
    }

    private static void AssertFromTheChannel(AuditEntry entry, AuditAction action)
    {
        Assert.Equal(action, entry.Action);
        Assert.Equal(AuditActor.Terminal, entry.Actor.Via);
        Assert.StartsWith("local channel", entry.Actor.Address, StringComparison.Ordinal);
    }

    private static byte[] Copy(byte[] key) => new KeyCopyFile(CheapHashing.ForKeyCopy).Write(key, new Secret(CopyPassword));

    // The engine's own certificates as a start under key finds them, made
    // there if there are none yet.
    private async Task<string[]> OwnFingerprintsAsync(byte[] key)
    {
        using OpcUaClient client = await OpcUaClient.CreateAsync(
            new OpcUaClientOptions(OpcUaFolder), DataSeal.PasswordWith(key, SealedPieceSecrets.UseOf(OpcUaLinkConfig.Section, OpcUaClient.KeyPasswordUse)), NullLoggerFactory.Instance, Ct);
        return [.. new OwnCertificateStore(client).List().Select(each => each.Sha256).Order(StringComparer.Ordinal)];
    }

    private static byte[] PlcCertificate()
    {
        using var key = ECDsa.Create();
        var request = new CertificateRequest("CN=PLC line 1", key, HashAlgorithmName.SHA256);
        using X509Certificate2 certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddYears(1));
        return certificate.Export(X509ContentType.Cert);
    }

    private static async Task AssertRefusedAsync(HttpClient client, string code, byte[] file, string password, string expected)
    {
        HttpResponseMessage refused = await RestoreAsync(client, code, file, password);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains(expected, await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    // The page started on the folder as it is, and the copy put back with the
    // code it wrote.
    private async Task<HttpResponseMessage> StartThenRestoreAsync(byte[] copy)
    {
        await StartAsync(_folder.Seal());
        string code = await File.ReadAllTextAsync(_folder.Code.Location, Ct);
        return await RestoreAsync(_client!, code, copy, CopyPassword);
    }

    private static async Task<HttpResponseMessage> RestoreAsync(HttpClient client, string code, byte[] file, string password)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/lost-key/restore")
        {
            Content = JsonContent.Create(new { code, file = Convert.ToBase64String(file), password })
        };
        return await client.SendAsync(request, Ct);
    }

    private sealed record Answer(LostKeyView LostKey);
}
