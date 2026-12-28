using CsCheck;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Audit;
using Xunit;

namespace DataRelay.WebStudio.Tests.Audit;

// The log is evidence: what holds for three entries in a month has to hold
// for any entries, over months and restarts.
[Collection(PropertyTests.Name)]
public sealed class AuditChainPropertyTest : IDisposable
{
    private static readonly string[] Vias = [AuditActor.Session, AuditActor.Nobody, AuditActor.DataRelay, AuditActor.Key("k1")];

    private static readonly Gen<string?> Text = Gen.Frequency((1, Gen.Const((string?)null)), (4, TextFuzz.Any.Select(text => (string?)text)));

    // Every action but AuditEndMissing: the log alone writes it, after its end
    // was lost and so never first, where the check rightly reports it.
    private static readonly Gen<AuditRecord> Record = Gen.Select(
        Gen.Enum<AuditAction>().Where(action => action != AuditAction.AuditEndMissing),
        Gen.Select(Text, Gen.Int[0, Vias.Length - 1].Select(at => Vias[at]), Text, (name, via, address) => new AuditActor(name, via, address)),
        Text,
        Text,
        Gen.Frequency((1, Gen.Const((AuditChange[]?)null)), (2, Gen.Select(TextFuzz.Any, Text, Text, (field, before, after) => new AuditChange(field, before, after)).Array[0, 3].Select(changes => (AuditChange[]?)changes))),
        Text,
        Gen.Frequency((1, Gen.Const((long?)null)), (2, Gen.Long[1, long.MaxValue].Select(refers => (long?)refers))),
        (action, actor, target, reason, changes, detail, refers) => new AuditRecord(action, actor, target, reason, changes, detail, refers));

    // One entry recorded after the days gone by since the one before, with
    // the log opened anew before it or not.
    private static readonly Gen<(AuditRecord Record, int Days, bool Restart)[]> Steps = Gen.Select(Record, Gen.Int[0, 40], Gen.Bool).Array[1, 8];

    private readonly string _root = Directory.CreateTempSubdirectory("datarelay-audit-chain-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Any entries, of any content, recorded across any months with the log
    // opened anew between any two, verify as intact from the first ever
    // written, every one counted, and are found newest first exactly as they
    // were recorded, each intact. Risk: a value the log cannot write back
    // as it was given, a month or a restart that breaks the chain, so that
    // an untouched log reads as tampered with or an entry reads otherwise
    // than it was written.
    [Fact]
    public async Task AnyEntries_ChainAndReadBackAsRecorded()
    {
        await Steps.SampleAsync(async steps =>
        {
            (string directory, DataSeal seal, List<AuditEntry> written) = await RecordedAsync(steps);
            using var log = new AuditLog(directory, seal, new ManualClock());

            AuditVerification verification = await log.VerifyAsync(Ct);
            AuditPage page = await log.FindPageAsync(new AuditQuery(Limit: AuditLog.MaxResults), Ct);

            Assert.Empty(verification.Problems);
            Assert.True(verification.FromOrigin);
            Assert.Equal(written.Count, verification.Entries);
            Assert.All(page.Entries, found => Assert.True(found.Intact));
            Assert.Equal(written.Count, page.Entries.Count);
            Assert.All(Enumerable.Reverse(written).Zip(page.Entries), pair => AssertSame(pair.First, pair.Second.Entry));
        }, iter: 100);
    }

    // Any line taken out of the log, the newest included, or any two lines of
    // a month swapped, is seen when the log is verified: a break in the chain,
    // an end missing, or, for the first entry ever written, a log that no
    // longer starts at the beginning. Risk: entries removed or
    // reordered by whoever holds the key, with the log still reading as the
    // one written.
    [Fact]
    public async Task AnyLineRemovedOrSwapped_IsSeen()
    {
        await Gen.Select(Steps.Where(steps => steps.Length >= 2), Gen.Int[0, int.MaxValue], Gen.Bool).SampleAsync(async (steps, at, swap) =>
        {
            (string directory, DataSeal seal, List<AuditEntry> written) = await RecordedAsync(steps);
            (string File, int Line)[] lines =
            [
                .. Directory.GetFiles(directory, "audit-*.sealed").Order(StringComparer.Ordinal)
                    .SelectMany(file => File.ReadAllLines(file).Select((_, line) => (file, line))),
            ];
            int chosen = at % lines.Length;
            (string file, int line) = lines[chosen];
            List<string> month = [.. File.ReadAllLines(file)];
            bool swapped = swap && line + 1 < month.Count;
            if (swapped)
            {
                (month[line], month[line + 1]) = (month[line + 1], month[line]);
            }
            else
            {
                month.RemoveAt(line);
            }

            File.WriteAllLines(file, month);
            using var log = new AuditLog(directory, seal, new ManualClock());
            AuditVerification verification = await log.VerifyAsync(Ct);

            Assert.True(!verification.Intact || (chosen == 0 && !swapped && !verification.FromOrigin), $"{(swapped ? "swapped" : "removed")} line {chosen} of {written.Count}");
        }, iter: 100);
    }

    private async Task<(string Directory, DataSeal Seal, List<AuditEntry> Written)> RecordedAsync((AuditRecord Record, int Days, bool Restart)[] steps)
    {
        string directory = Directory.CreateDirectory(Path.Combine(_root, Guid.NewGuid().ToString("N"))).FullName;
        DataSeal seal = TestSeal.In(directory);
        var clock = new ManualClock();
        List<AuditEntry> written = [];
        var log = new AuditLog(directory, seal, clock);
        try
        {
            foreach ((AuditRecord record, int days, bool restart) in steps)
            {
                clock.Advance(TimeSpan.FromDays(days));
                if (restart)
                {
                    log.Dispose();
                    log = new AuditLog(directory, seal, clock);
                }

                AuditEntry entry = await log.RecordAsync(record, Ct);
                written.Add(new AuditEntry(entry.Sequence, entry.Time, record.Action, record.Actor, record.Target, record.Reason, record.Changes, record.Detail, record.Refers, entry.Previous));
            }
        }
        finally
        {
            log.Dispose();
        }

        return (directory, seal, written);
    }

    // Every field, the changes by content: a record compares a list by
    // reference.
    private static void AssertSame(AuditEntry expected, AuditEntry actual)
    {
        Assert.Equal(expected with { Changes = null }, actual with { Changes = null });
        Assert.Equal(expected.Changes, actual.Changes);
    }
}
