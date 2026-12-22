using System.Net;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Hosting;
using DataRelay.WebStudio.StartOver;
using DataRelay.WebStudio.Tests.Access;
using DataRelay.WebStudio.Tests.Unlock;
using DataRelay.WebStudio.Unlock;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

public sealed class LockedStartTest : IDisposable
{
    private static readonly KeySlots Slots = CheapHashing.KeySlots;
    private static readonly Secret Password = new("Mario's own long password");

    private readonly string _root = Directory.CreateTempSubdirectory("datarelay-locked-start-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Data => Path.Combine(_root, "data");

    // With no page the local channel asks: the start writes the code for a
    // key copy, waits with the key locked through every wrong answer sent
    // there, ends unlocked on the right one, and records in the audit log who
    // unlocked, that it was on the channel, and after how many wrong answers,
    // the count read as a sentence (one answer, otherwise answers); tried
    // after none, one and two wrong passwords. A start refused instead would
    // leave a service run with --no-web and key passwords no way to start; a
    // wait that ended on a wrong answer would leave the plant stopped for a
    // typo; without the entry nobody could tell who started it again.
    [Theory]
    [InlineData(0, "Channel; 0 wrong answers before")]
    [InlineData(1, "Channel; 1 wrong answer before")]
    [InlineData(2, "Channel; 2 wrong answers before")]
    public async Task AnUnlockOnTheChannel_WaitsThroughWrongAnswers_AndIsRecorded(int wrong, string detail)
    {
        (DataSeal seal, SlotKeeper keeper) = LockedKey.Under(_root, Slots, "Mario", Password);

        Task<LockedStart.Outcome> running = RunAsync(seal, keeper, Ct);
        using HttpClient client = ChannelClient.For(LocalChannel.Of(Data));
        using HttpResponseMessage locked = await ChannelClient.WhenListeningAsync(() => client.GetAsync("/api/access", Ct), running, Ct);
        bool codeWritten = File.Exists(new StartOverCode(Data).Location);
        for (int i = 0; i < wrong; i++)
        {
            using HttpResponseMessage refused = await ChannelClient.UnlockAsync(client, new Secret("wrong"), Ct);
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        bool stillLocked = !running.IsCompleted && seal.KeyState == DataKeyState.Locked;
        using HttpResponseMessage unlocked = await ChannelClient.UnlockAsync(client, Password, Ct);

        Assert.True(codeWritten);
        Assert.True(stillLocked);
        Assert.Equal(HttpStatusCode.OK, unlocked.StatusCode);
        Assert.IsType<LockedStart.Outcome.KeyUnlocked>(await running);
        using var audit = new AuditLog(AuditLog.DirectoryIn(Data), seal, TimeProvider.System);
        AuditEntry entry = Assert.Single(await audit.FindAsync(new AuditQuery(), Ct));
        Assert.Equal(AuditAction.DataKeyUnlocked, entry.Action);
        Assert.Equal(new AuditActor("Mario", AuditActor.Password, null), entry.Actor);
        Assert.Equal(detail, entry.Detail);
    }

    // A key copy found put back while the start waits, with no entry known
    // to be written for it, is recorded by the start as a key restored by the
    // start-over code, under the key's identity. Without it a key put back
    // outside the page would leave no trace in the log.
    [Fact]
    public async Task AKeyCopyPutBackUnrecorded_IsRecordedByTheStart()
    {
        (DataSeal seal, SlotKeeper keeper) = LockedKey.Under(_root, Slots, "Mario", Password);
        await LockedKey.PutBackAsync(seal, Slots, "Mario", Password, Ct);

        Task<LockedStart.Outcome> running = RunAsync(seal, keeper, Ct);
        using HttpClient client = ChannelClient.For(LocalChannel.Of(Data));
        using HttpResponseMessage _ = await ChannelClient.WhenListeningAsync(() => ChannelClient.UnlockAsync(client, Password, Ct), running, Ct);
        LockedStart.Outcome outcome = await running;

        Assert.IsType<LockedStart.Outcome.KeyUnlocked>(outcome);
        using var audit = new AuditLog(AuditLog.DirectoryIn(Data), seal, TimeProvider.System);
        AuditEntry entry = Assert.Single(await audit.FindAsync(new AuditQuery(), Ct));
        Assert.Equal(AuditAction.DataKeyRestored, entry.Action);
        Assert.Equal(new AuditActor(null, AuditActor.StartOverCode, null), entry.Actor);
        Assert.Equal(seal.KeyId, entry.Detail);
    }

    // A locked start asked to stop before anybody unlocks ends as stopped,
    // the key still locked, and its routes no longer answer on the channel.
    // Waiting on for an unlock would keep a service told to stop from ever
    // stopping; routes left answering would hold the channel the next start
    // needs.
    [Fact]
    public async Task AStopBeforeAnUnlock_EndsTheWait_AndFreesTheChannel()
    {
        (DataSeal seal, SlotKeeper keeper) = LockedKey.Under(_root, Slots, "Mario", Password);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        Task<LockedStart.Outcome> running = RunAsync(seal, keeper, stop.Token);
        using (HttpClient client = ChannelClient.For(LocalChannel.Of(Data)))
        {
            using HttpResponseMessage _ = await ChannelClient.WhenListeningAsync(() => client.GetAsync("/api/access", Ct), running, Ct);
        }

        await stop.CancelAsync();

        Assert.IsType<LockedStart.Outcome.Stopped>(await running);
        Assert.Equal(DataKeyState.Locked, seal.KeyState);
        using HttpClient after = ChannelClient.For(LocalChannel.Of(Data));
        await Assert.ThrowsAsync<HttpRequestException>(() => after.GetAsync("/api/access", Ct));
    }

    // A code for a key copy that cannot be written, here for a folder in its
    // place, refuses the start and says where. A start that waited without
    // it would leave whoever forgot every password no way back; one that
    // ended in the exception would not say where to look.
    [Fact]
    public async Task ACodeThatCannotBeWritten_RefusesTheStart_SayingWhere()
    {
        (DataSeal seal, SlotKeeper keeper) = LockedKey.Under(_root, Slots, "Mario", Password);
        string location = new StartOverCode(Data).Location;
        Directory.CreateDirectory(location);

        LockedStart.Outcome outcome = await RunAsync(seal, keeper, Ct);

        Assert.Contains(location, Assert.IsType<LockedStart.Outcome.Refused>(outcome).Why, StringComparison.Ordinal);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    // Without the page, so only the local channel asks, until stop.
    private Task<LockedStart.Outcome> RunAsync(DataSeal seal, SlotKeeper keeper, CancellationToken stop) =>
        LockedStart.RunAsync(new LockedStart.Place(seal, keeper, CheapHashing.Files, [], Data), LocalChannel.Of(Data), pages: null, owner: null, NullLogger.Instance, stop).WaitAsync(Ct);
}
