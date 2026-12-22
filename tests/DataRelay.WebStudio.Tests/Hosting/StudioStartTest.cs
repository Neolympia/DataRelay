using System.Net;
using System.Text;
using DataRelay.Engine.Logs;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Hosting;
using DataRelay.WebStudio.Snapshot;
using DataRelay.WebStudio.Tests.Access;
using DataRelay.WebStudio.Unlock;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

public sealed class StudioStartTest : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("datarelay-studio-start-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    // A snapshot waiting to be restored that cannot be put in place refuses
    // the start with a reason that names the folder it waits in, before the
    // engine or the studio starts, and leaves it waiting; the fault here is
    // the accounts' file standing in for a folder. Going on would run
    // stations of the snapshot with credentials of before, a mix nobody ever
    // configured.
    [Fact]
    public async Task ASnapshotThatCannotBePutInPlace_RefusesTheStart()
    {
        StartPlace place = Place();
        var snapshot = new SnapshotPlace(place.Data, place.Configuration, place.Protocols, place.Seal);
        SealedFolder access = AccessSetup.FolderIn(_root, place.Seal);
        access.Write(UserStore.FileName, Encoding.UTF8.GetBytes("""{"schemaVersion":1,"users":[]}"""));
        snapshot.Pending.Put(snapshot.Folders.Collect("OLD-PC", DateTimeOffset.UnixEpoch), "Ada", Role.Owner, DateTimeOffset.UnixEpoch);
        string usersFile = access.PathOf(UserStore.FileName);
        File.Delete(usersFile);
        Directory.CreateDirectory(usersFile);

        StudioStart.Outcome outcome = await StudioStart.RunAsync(place, new LogAliases(), LocalChannel.Of(_root), web: null, owner: null, NullLoggerFactory.Instance).WaitAsync(Ct);

        StudioStart.Outcome.Refused refused = Assert.IsType<StudioStart.Outcome.Refused>(outcome);
        Assert.Contains(SnapshotPlace.FolderIn(_root), refused.Why, StringComparison.Ordinal);
        Assert.Equal(SealedState.Sealed, snapshot.Pending.Read().State);
    }

    // A start without the web ends once a restore is asked at its first
    // start, with exit code 3 for the start that puts the snapshot in place,
    // and, with no network to serve, it made no HTTPS certificate of its
    // own. Ended with 0, a service manager would leave DataRelay stopped and
    // the snapshot never put in place; a certificate made for no network
    // would lie in the data folder, listed as the studio's identity.
    [Fact]
    public async Task ARestoreAtTheFirstStart_EndsToStartAgain_WithNoCertificateMade()
    {
        (byte[] copy, byte[] snapshot) = await CopiesAsync();
        LocalChannel channel = LocalChannel.Of(_root);

        Task<StudioStart.Outcome> running = StudioStart.RunAsync(Place(), new LogAliases(), channel, web: null, owner: null, NullLoggerFactory.Instance).WaitAsync(Ct);
        using HttpClient client = ChannelClient.For(channel);
        using HttpResponseMessage restored = await ChannelClient.WhenListeningAsync(() => RestoreAsync(client, copy, snapshot), running, Ct);

        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
        Assert.Equal(new StudioStart.Outcome.Ended(ExitCode.StartAgain), await running);
        Assert.False(File.Exists(SelfSignedCertificate.FileIn(_root)));
    }

    private StartPlace Place()
    {
        string stations = Path.Combine(_root, "stations");
        Directory.CreateDirectory(stations);
        var keeper = new SlotKeeper(new PlainKeyKeeper());
        DataSeal seal = StudioSeal.Of(stations, Path.Combine(_root, "secrets"), _root, keeper);
        return new StartPlace(stations, _root, Path.Combine(_root, "protocols"), Path.Combine(_root, "secrets"), seal, keeper, CheapHashing.Files);
    }

    private static async Task<(byte[] Copy, byte[] Snapshot)> CopiesAsync()
    {
        await using StudioHost source = await StudioHost.StartAsync();
        return await FirstStartCopies.OfAsync(source);
    }

    private static async Task<HttpResponseMessage> RestoreAsync(HttpClient client, byte[] copy, byte[] snapshot)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/first-start/restore") { Content = JsonContent.Create(FirstStartCopies.Body(copy, FirstStartCopies.CopyPassword, snapshot, null)) };
        return await client.SendAsync(request, Ct);
    }
}
