using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Audit;
using Xunit;

namespace DataRelay.WebStudio.Tests.Audit;

// The audit log on a volume filled to the last byte (FullVolume).
public sealed class AuditLogOnAFullDiskTest(FullVolume volume) : IClassFixture<FullVolume>
{
    private static readonly AuditActor Mario = new("mario", "session", "10.0.0.7");

    // On a full disk the entry that does not fit is refused, and the change
    // it would describe never runs; once there is room the log goes on, and
    // the chain verifies intact with every entry written before and after.
    // Entries are written until one is refused, since the last cluster of
    // the file still takes a few. Risk: a change made with no entry for it,
    // or a line torn by the full disk that breaks the chain for good.
    [Fact]
    public async Task OnAFullDisk_TheChangeNeverRuns_AndTheChainGoesOnOnceThereIsRoom()
    {
        volume.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string folder = Directory.CreateDirectory(Path.Combine(volume.Root, "audit")).FullName;
        DataSeal seal = TestSeal.In(folder);
        using var log = new AuditLog(folder, seal, new ManualClock());
        await log.RecordAsync(Saved(), ct);

        volume.Fill();
        int written = 1;
        bool ran = false;
        try
        {
            while (true)
            {
                Assert.True(written < 1_000, "The full disk took a thousand entries.");
                try
                {
                    await log.RecordAsync(Saved(), () =>
                    {
                        ran = true;
                        return Task.CompletedTask;
                    }, ct);
                }
                catch (AuditUnavailableException)
                {
                    break;
                }

                written++;
                ran = false;
            }

            Assert.False(ran);
        }
        finally
        {
            volume.Free();
        }

        await log.RecordAsync(Saved(), ct);
        AuditVerification verification = await log.VerifyAsync(ct);
        Assert.True(verification.Intact, string.Join("; ", verification.Problems));
        Assert.Equal(written + 1, verification.Entries);
    }

    private static AuditRecord Saved() => new(AuditAction.StationSaved, Mario, "line3");
}
