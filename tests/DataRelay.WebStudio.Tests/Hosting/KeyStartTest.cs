using System.Text.Json;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Logs;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Hosting;
using DataRelay.WebStudio.Tests.Access;
using DataRelay.WebStudio.Tests.StartOver;
using DataRelay.WebStudio.Tests.Unlock;
using DataRelay.WebStudio.Unlock;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

// The key's part of the start, without the web, where only the local channel
// answers: the pages it serves with the web are tested on their own
// (LostKeyApiTest, UnlockApiTest).
public sealed class KeyStartTest : IDisposable
{
    private readonly LostKeyFolder _folder = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _folder.Dispose();

    // Without the web, a key that will not open is met on the local channel
    // by the routes that put it back or start over, until DataRelay is asked
    // to stop, and the code to start over is written where there was none.
    // An engine started on it could read no station; a start refused instead
    // would leave a service run with --no-web no way to put its key back;
    // without the code, nobody could start over.
    [Fact]
    public async Task AKeyThatWillNotOpen_WithoutTheWeb_IsMetOnTheChannel_AndWritesTheCode()
    {
        var keeper = new SlotKeeper(new PlainKeyKeeper());
        _folder.KeepThenLose();
        File.Delete(_folder.Code.Location);
        DataSeal seal = _folder.Seal(keeper);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        Task<KeyStart.Outcome> running = RunAsync(PlaceOf(seal, keeper), stop.Token);
        using HttpClient client = ChannelClient.For(LocalChannel.Of(_folder.Data));
        using HttpResponseMessage access = await ChannelClient.WhenListeningAsync(() => client.GetAsync("/api/access", Ct), running, Ct);
        JsonElement lostKey = (await access.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("lostKey");
        await stop.CancelAsync();

        Assert.Equal(JsonValueKind.Object, lostKey.ValueKind);
        Assert.IsType<KeyStart.Outcome.Stopped>(await running);
        Assert.True(File.Exists(_folder.Code.Location));
    }

    // A key that opens lets the start go on and removes a code to start over
    // left from an earlier start. A code left beside a working key would let
    // whoever reads it set that key, and everything kept under it, aside.
    [Fact]
    public async Task AKeyThatOpens_GoesOn_AndRemovesAnOldCode()
    {
        var keeper = new SlotKeeper(new PlainKeyKeeper());
        DataSeal seal = _folder.Seal(keeper);
        StationFile.SealedIn(_folder.Stations, seal).Write("line1", [1]);
        _folder.Code.WriteNew();

        KeyStart.Outcome outcome = await RunAsync(PlaceOf(seal, keeper), Ct);

        Assert.IsType<KeyStart.Outcome.Opened>(outcome);
        Assert.False(File.Exists(_folder.Code.Location));
    }

    // A key locked under the administrators' passwords, once unlocked on the
    // local channel, lets the start go on as if it had opened by itself: the
    // code the locked start wrote for a key copy is removed. Left there, the
    // code of a lock already over would outlive it beside a working key.
    [Fact]
    public async Task ALockedKeyUnlockedOnTheChannel_GoesOn()
    {
        var password = new Secret("Mario's own long password");
        (DataSeal seal, SlotKeeper keeper) = LockedKey.Under(_folder.Data, CheapHashing.KeySlots, "Mario", password);

        Task<KeyStart.Outcome> running = RunAsync(PlaceOf(seal, keeper), Ct);
        using HttpClient client = ChannelClient.For(LocalChannel.Of(_folder.Data));
        using HttpResponseMessage unlocked = await ChannelClient.WhenListeningAsync(() => ChannelClient.UnlockAsync(client, password, Ct), running, Ct);
        KeyStart.Outcome outcome = await running;

        Assert.Equal(System.Net.HttpStatusCode.OK, unlocked.StatusCode);
        Assert.IsType<KeyStart.Outcome.Opened>(outcome);
        Assert.False(File.Exists(_folder.Code.Location));
    }

    // A key that opens begins the aliases, and a dictionary of aliases that
    // will not unseal is moved beside itself, kept as it was, while a new one
    // begins. Without the aliases the process logs would name the plant in
    // the clear; a damaged dictionary left in place would keep no alias
    // learnt from then on, or be written over with every value it held.
    [Fact]
    public async Task AKeyThatOpens_BeginsTheAliases_AndSetsADamagedDictionaryAside()
    {
        var keeper = new SlotKeeper(new PlainKeyKeeper());
        DataSeal seal = _folder.Seal(keeper);
        StationFile.SealedIn(_folder.Stations, seal).Write("line1", [1]);
        string dictionary = LogAliases.SealedIn(_folder.Data, seal).PathOf(LogAliases.DictionaryName);
        Directory.CreateDirectory(Path.GetDirectoryName(dictionary)!);
        await File.WriteAllBytesAsync(dictionary, [1, 2, 3], Ct);
        var aliases = new LogAliases();

        KeyStart.Outcome outcome = await RunAsync(PlaceOf(seal, keeper), Ct, aliases);

        Assert.IsType<KeyStart.Outcome.Opened>(outcome);
        Assert.True(aliases.Active);
        Assert.False(aliases.DictionaryWillNotOpen);
        string aside = Assert.Single(Directory.GetFiles(Path.GetDirectoryName(dictionary)!, Path.GetFileName(dictionary) + ".unreadable-*"));
        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(aside, Ct));
    }

    private StartPlace PlaceOf(DataSeal seal, SlotKeeper keeper) =>
        new(_folder.Stations, _folder.Data, Path.Combine(_folder.Data, "protocols"), _folder.Secrets, seal, keeper, CheapHashing.Files);

    private static Task<KeyStart.Outcome> RunAsync(StartPlace place, CancellationToken stop, LogAliases? aliases = null) =>
        KeyStart.RunAsync(place, aliases ?? new LogAliases(), LocalChannel.Of(place.Data), pages: null, owner: null, NullLogger.Instance, stop).WaitAsync(Ct);
}
