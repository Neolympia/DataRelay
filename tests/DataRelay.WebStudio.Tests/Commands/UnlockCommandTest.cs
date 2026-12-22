using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Hosting;
using DataRelay.WebStudio.Tests.Access;
using DataRelay.WebStudio.Tests.Hosting;
using DataRelay.WebStudio.Tests.Unlock;
using DataRelay.WebStudio.Unlock;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using static DataRelay.WebStudio.Tests.Commands.CommandRun;

namespace DataRelay.WebStudio.Tests.Commands;

// DataRelay unlock, against a start that waits for an administrator's
// password, over its local channel.
public sealed class UnlockCommandTest
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // unlock opens a key waiting under the administrators' passwords with a
    // name and a password sent through the route, and the unlock is
    // recorded as made on the channel. It is the only way to unlock from a
    // terminal, the process never asking at its own console.
    [Fact]
    public async Task Unlock_OpensTheKey_ThroughTheRoute()
    {
        string root = Directory.CreateTempSubdirectory("datarelay-unlock-command-").FullName;
        try
        {
            var password = new Secret("Mario's own long password");
            (DataSeal seal, SlotKeeper keeper) = LockedKey.Under(root, CheapHashing.KeySlots, "Mario", password);
            string data = Path.Combine(root, "data");
            var channel = LocalChannel.Of(data);
            Task<LockedStart.Outcome> running = LockedStart.RunAsync(new LockedStart.Place(seal, keeper, CheapHashing.Files, [], data), channel, pages: null, owner: null, NullLogger.Instance, Ct);
            using (HttpClient client = ChannelClient.For(channel))
            using (HttpResponseMessage _ = await ChannelClient.WhenListeningAsync(() => client.GetAsync("/api/access", Ct), running, Ct))
            {
            }

            Run unlocked = await RunAsync(channel.Address, ["unlock", "--account", "Mario"], password.Reveal());

            Assert.Equal((ExitCode.Done, $"Unlocked; DataRelay is starting.{Environment.NewLine}"), (unlocked.Exit, unlocked.Out));
            Assert.IsType<LockedStart.Outcome.KeyUnlocked>(await running.WaitAsync(Ct));
            using var audit = new AuditLog(AuditLog.DirectoryIn(data), seal, TimeProvider.System);
            AuditEntry entry = Assert.Single(await audit.FindAsync(new AuditQuery(), Ct));
            Assert.StartsWith(nameof(UnlockWay.Channel), entry.Detail, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // unlock with a key that waits for nobody says so before asking any
    // password: a password typed for nothing is one more typed in vain.
    [Fact]
    public async Task Unlock_WithNoKeyWaiting_AsksNothing()
    {
        await using StudioHost host = await StudioHost.StartAsync();

        Run unlocked = await RunAsync(host, ["unlock"]);

        Assert.Equal((ExitCode.Declined, 0), (unlocked.Exit, unlocked.Asked));
        Assert.Contains("not waiting for a password", unlocked.Error, StringComparison.Ordinal);
    }
}
