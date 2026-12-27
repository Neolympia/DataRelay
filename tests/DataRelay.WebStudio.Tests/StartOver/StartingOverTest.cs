using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.StartOver;
using Xunit;

namespace DataRelay.WebStudio.Tests.StartOver;

public sealed class StartingOverTest : IDisposable
{
    private static readonly AuditActor Actor = new(null, AuditActor.StartOverCode, "127.0.0.1");

    private readonly LostKeyFolder _folder = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Starting over moves the log's months, sealed under the lost key, into a
    // folder named before-<time> beside them, and none of it into the folder
    // set aside; the entry for starting over is then the first of a new chain,
    // from the origin, naming both places. Tried with one entry written while
    // the key opened. Set aside with the rest, the log would be deleted after
    // ninety days; left in place, its last hash unreadable, no chain could go
    // on from it.
    [Fact]
    public async Task TheOldLog_IsPutAsideBesideIt_AndANewChainStarts()
    {
        byte[] working = _folder.KeepThenLose();
        await File.WriteAllBytesAsync(_folder.KeyFile, working, Ct);
        DataSeal seal = _folder.Seal();
        string directory = AuditLog.DirectoryIn(_folder.Data);
        using var audit = new AuditLog(directory, seal, TimeProvider.System);
        await audit.RecordAsync(new AuditRecord(AuditAction.StationSaved, Actor, Target: "line1"), Ct);
        _folder.Lose();

        string place = (await StartingOver.RunAsync(seal, _folder.Data, audit, Actor, TimeProvider.System)).SetAsideIn!;

        string before = Assert.Single(Directory.GetDirectories(directory));
        Assert.StartsWith("before-", Path.GetFileName(before), StringComparison.Ordinal);
        Assert.Single(Directory.GetFiles(before, "audit-*" + DataSeal.Extension));
        Assert.Empty(Directory.GetFiles(place, "audit-*", SearchOption.AllDirectories));
        AuditEntry entry = Assert.Single(await audit.FindAsync(new AuditQuery(), Ct));
        Assert.Equal(AuditAction.StartedOver, entry.Action);
        Assert.Equal(1, entry.Sequence);
        Assert.Equal($"{place}; {before}", entry.Detail);
        AuditVerification verified = await audit.VerifyAsync(Ct);
        Assert.True(verified.Intact);
        Assert.True(verified.FromOrigin);
    }

    public void Dispose() => _folder.Dispose();
}
