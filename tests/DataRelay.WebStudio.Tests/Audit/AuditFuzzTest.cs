using CsCheck;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Audit;
using Xunit;

namespace DataRelay.WebStudio.Tests.Audit;

// The log's lines are what whoever holds the data key wrote: DataRelay, or
// someone rewriting an entry, which the log exists to show rather than to
// stumble on.
[Collection(PropertyTests.Name)]
public sealed class AuditFuzzTest : IDisposable
{
    private static readonly AuditActor Mario = new("mario", AuditActor.Session, "10.0.0.7");

    private readonly string _root = Directory.CreateTempSubdirectory("datarelay-audit-fuzz-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Whatever lines a month's file holds, each an entry DataRelay wrote with
    // a few edits made under the key, the log is still searched with every
    // filter, verified, and written on after the last entry it can read, and
    // none of these throws; what a search finds has an actor with how they
    // acted, the link to the entry before and a field for each change, the
    // missing ones given as absent. An exception would leave the auditor
    // without the page that shows the edits, and stop every change waiting
    // to be recorded, since nothing changes without its entry; a null found
    // would break the page that shows it.
    [Fact]
    public async Task AnyLinesUnderTheKey_AreSearchedVerifiedAndWrittenOn()
    {
        DataSeal seal = TestSeal.In(_root);
        var clock = new ManualClock();
        string[] written = await WrittenAsync(seal, clock);
        Gen<string[]> files = Gen.Frequency((1, Gen.Int[0, written.Length - 1].Select(at => written[at])), (3, JsonFuzz.Edited(written))).Array[1, 5];
        var everyFilter = new AuditQuery(DateTimeOffset.UnixEpoch, DateTimeOffset.MaxValue, "mario", AuditAction.StationSaved, "line3", new AuditCursor("audit-2026-09.sealed", long.MaxValue));

        await files.SampleAsync(async lines =>
        {
            string directory = Directory.CreateDirectory(Path.Combine(_root, Guid.NewGuid().ToString("N"))).FullName;
            SealedAuditLines.Write(seal, Path.Combine(directory, "audit-2026-09.sealed"), lines);
            using var log = new AuditLog(directory, seal, clock);

            await log.FindPageAsync(everyFilter, Ct);
            AuditPage page = await log.FindPageAsync(new AuditQuery(), Ct);
            Assert.All(page.Entries, found => Assert.True(found.Entry is { Actor.Via: not null, Previous: not null } && found.Entry.Changes?.All(change => change is { Field: not null }) != false));
            await log.VerifyAsync(Ct);
            await log.RecordAsync(new AuditRecord(AuditAction.StationSaved, Mario, "line3"), Ct);
        }, iter: 200);
    }

    // Three entries as DataRelay writes them, opened to their plain lines.
    private async Task<string[]> WrittenAsync(DataSeal seal, ManualClock clock)
    {
        string directory = Path.Combine(_root, "written");
        using var log = new AuditLog(directory, seal, clock);
        await log.RecordAsync(new AuditRecord(AuditAction.StationSaved, Mario, "line3", "a reason", [new AuditChange("plc.endpoint", "opc.tcp://a", "opc.tcp://b")]), Ct);
        await log.RecordAsync(new AuditRecord(AuditAction.StationApplied, Mario, "line3", Detail: "a detail", Refers: 1), Ct);
        await log.RecordAsync(new AuditRecord(AuditAction.StationDeleted, new AuditActor(null, AuditActor.Nobody, null)), Ct);
        return SealedAuditLines.Open(seal, Path.Combine(directory, "audit-2026-09.sealed"));
    }
}
