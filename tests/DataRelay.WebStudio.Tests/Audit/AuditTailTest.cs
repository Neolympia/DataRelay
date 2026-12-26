using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Audit;
using Xunit;

namespace DataRelay.WebStudio.Tests.Audit;

public sealed class AuditTailTest : IDisposable
{
    private static readonly AuditActor Mario = new("mario", AuditActor.Session, "10.0.0.7");

    private readonly string _directory = Directory.CreateTempSubdirectory("datarelay-tail-").FullName;
    private readonly ManualClock _clock = new();
    private readonly DataSeal _seal;
    private readonly AuditLog _log;

    public AuditTailTest()
    {
        _seal = TestSeal.In(_directory);
        _log = new AuditLog(_directory, _seal, _clock);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string September => Path.Combine(_directory, "audit-2026-09.sealed");

    public void Dispose()
    {
        _log.Dispose();
        Directory.Delete(_directory, recursive: true);
    }

    // A tail hands out each line once and then only what was added, across
    // the monthly files in order, with the text exactly as it was written,
    // opened. Tried with two entries, a read, one more, a read, one in the next
    // month. Reading the same line twice would send it twice; losing one is
    // the copy's whole failure.
    [Fact]
    public async Task ATail_HandsOutEachLineOnce_AcrossTheMonths()
    {
        AuditTail tail = _log.NewTail();
        Assert.Empty(await tail.ReadAsync(Ct));

        await RecordAsync(2);
        Assert.Equal([1L, 2L], await SequencesAsync(tail));
        Assert.Empty(await tail.ReadAsync(Ct));

        await RecordAsync(1);
        IReadOnlyList<AuditLogLine> third = await tail.ReadAsync(Ct);
        Assert.Equal(SealedAuditLines.Open(_seal, September)[2], Assert.Single(third).Text);

        _clock.Advance(TimeSpan.FromDays(40));
        await RecordAsync(1);
        Assert.Equal([4L], await SequencesAsync(tail));
    }

    // With a key that will not open a tail hands out nothing and says the log
    // is unavailable, and once the key opens again it hands out the same
    // lines, none skipped. Tried with one entry read while the key was lost.
    // Moving past lines it could not open would leave them out of the copy
    // for good.
    [Fact]
    public async Task ATail_WithTheKeyLost_HandsOutTheSameLinesOnceItOpens()
    {
        await RecordAsync(1);
        AuditTail tail = _log.NewTail();
        string keyFile = _seal.KeyFile!;
        byte[] working = await File.ReadAllBytesAsync(keyFile, Ct);
        await File.WriteAllBytesAsync(keyFile, [1, 2, 3], Ct);

        await Assert.ThrowsAsync<AuditUnavailableException>(() => tail.ReadAsync(Ct));

        await File.WriteAllBytesAsync(keyFile, working, Ct);
        Assert.Equal([1L], await SequencesAsync(tail));
    }

    // A last line with no end yet may still be being written, so it waits for
    // its end; a line torn by a crash, already followed by another, has lost
    // the shape of an entry and is stepped over. Tried with half a line at
    // the end of the file, read before and after the log, opened again as
    // after that crash, writes the next entry.
    [Fact]
    public async Task ATail_WaitsForALinesEnd_AndStepsOverATornOne()
    {
        await RecordAsync(1);
        await File.AppendAllTextAsync(September, "{\"entry\":{\"seq", Ct);

        AuditTail tail = _log.NewTail();
        Assert.Equal([1L], await SequencesAsync(tail));
        Assert.Empty(await tail.ReadAsync(Ct));

        using var reopened = new AuditLog(_directory, _seal, _clock);
        await reopened.RecordAsync(new AuditRecord(AuditAction.SignedIn, Mario), Ct);
        Assert.Equal([2L], await SequencesAsync(tail));
    }

    // A line altered after it was written is handed out like any other: it
    // is what the copy exists to show, and leaving it out would hide it.
    [Fact]
    public async Task ATail_HandsOutALineThatNoLongerMatchesItsHash()
    {
        await RecordAsync(1);
        SealedAuditLines.Write(_seal, September, SealedAuditLines.Open(_seal, September).Select(line => line.Replace("mario", "maria", StringComparison.Ordinal)));

        AuditLogLine read = Assert.Single(await _log.NewTail().ReadAsync(Ct));

        Assert.Contains("maria", read.Text, StringComparison.Ordinal);
    }

    // A month whose pending lines are all unusable, torn by a crash or no
    // longer shaped like an entry, does not end the reading: one read steps over
    // them and hands out the usable lines of the next month, so the copy never
    // sees an empty answer that means "nothing yet" while entries wait behind.
    // Tried with September's two whole lines both unusable and one entry in
    // October. The risk: a copy that stops for good at the first month of
    // damaged lines.
    [Fact]
    public async Task ATail_StepsOverAMonthOfUnusableLines_ToTheNextMonthsEntries()
    {
        await RecordAsync(1);
        _clock.Advance(TimeSpan.FromDays(40));
        await RecordAsync(1);
        SealedAuditLines.Write(_seal, September, ["not an entry", "{}"]);

        Assert.Equal([2L], await SequencesAsync(_log.NewTail()));
    }

    // A large log is read a piece at a time, and every line still arrives
    // whole, including one longer than the piece. Tried with 3000 entries
    // whose text comes to more than one piece, and a single entry of 1.5 MB.
    // Holding a large log in memory at once, or cutting a long entry at the
    // piece's edge, would each break the first copy.
    [Fact]
    public async Task ATail_ReadsALargeLogInPieces_WithEveryLineWhole()
    {
        string padding = new('x', 500);
        for (int each = 0; each < 3000; each++)
        {
            await _log.RecordAsync(new AuditRecord(AuditAction.SignedIn, Mario, Detail: padding), Ct);
        }

        await _log.RecordAsync(new AuditRecord(AuditAction.SignedIn, Mario, Detail: new string('y', 1_500_000)), Ct);

        AuditTail tail = _log.NewTail();
        List<long> sequences = [];
        int pieces = 0;
        while (await tail.ReadAsync(Ct) is { Count: > 0 } lines)
        {
            pieces++;
            sequences.AddRange(lines.Select(line => line.Sequence));
        }

        Assert.Equal(Enumerable.Range(1, 3001).Select(each => (long)each), sequences);
        Assert.True(pieces > 1, $"Read in {pieces} piece(s).");
    }

    // A tail reads the log while the file is held open for writing, as the
    // log holds it while it appends an entry. The copy runs beside the log,
    // and a read refused then would stop the copy whenever an entry is
    // written while it reads.
    [Fact]
    public async Task ATail_ReadsWhileTheLogIsHeldForWriting()
    {
        await RecordAsync(1);
        AuditTail tail = _log.NewTail();

        using (new FileStream(September, FileMode.Append, FileAccess.Write, FileShare.Read))
        {
            Assert.Equal([1L], await SequencesAsync(tail));
        }
    }

    // A line handed out carries the time its entry was recorded, which the
    // copy sends as the syslog message's own time. Without it the syslog
    // server would date every entry by when the copy reached it.
    [Fact]
    public async Task ALine_CarriesTheTimeItsEntryWasRecorded()
    {
        await RecordAsync(1);

        AuditLogLine line = Assert.Single(await _log.NewTail().ReadAsync(Ct));

        Assert.Equal(_clock.GetUtcNow(), line.Time);
    }

    // A line longer than what is read at once comes whole, and does not bring
    // with it all that was written after: that comes with the next readings.
    // Risk: one very long entry making the copy hold the rest of the log in
    // memory, however much it is.
    [Fact]
    public async Task ATail_ReadsALongLineToItsEnd_AndNotTheLogAfterIt()
    {
        string text = new('x', 1024 * 1024);
        for (int entry = 0; entry < 8; entry++)
        {
            await _log.RecordAsync(new AuditRecord(AuditAction.StationApplied, Mario, "line1", Reason: text), Ct);
        }

        AuditTail tail = _log.NewTail();
        IReadOnlyList<AuditLogLine> first = await tail.ReadAsync(Ct);
        List<long> all = [.. first.Select(line => line.Sequence)];
        while (await tail.ReadAsync(Ct) is { Count: > 0 } more)
        {
            all.AddRange(more.Select(line => line.Sequence));
        }

        Assert.InRange(first.Count, 1, 3);
        Assert.Equal(Enumerable.Range(1, 8).Select(sequence => (long)sequence), all);
    }

    private static async Task<IEnumerable<long>> SequencesAsync(AuditTail tail) =>
        (await tail.ReadAsync(Ct)).Select(line => line.Sequence);

    private async Task RecordAsync(int times)
    {
        for (int each = 0; each < times; each++)
        {
            await _log.RecordAsync(new AuditRecord(AuditAction.SignedIn, Mario), Ct);
        }
    }
}
