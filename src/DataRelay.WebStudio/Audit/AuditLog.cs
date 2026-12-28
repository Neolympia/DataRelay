using System.Globalization;
using System.Text;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Audit;

// The record of who changed what, when and why. It is only ever added to:
// nothing here rewrites or removes a line, only the start of one the disk
// refused halfway is taken back, and nothing deletes a file -
// archiving old months is for whoever runs the machine. Each line is sealed
// under the data key, so without it a line can be neither read nor altered,
// and each entry carries the hash of the one before, so a line taken out of
// the middle shows up when the chain is checked, and the newest ones cut off
// by the end kept apart (AuditEnd). Whoever can open the key, the service's
// account or an administrator of the machine, can still rewrite an entry and
// every one after it. Only a copy kept off this machine catches that, as it
// does the whole folder removed or put back as it was before.
public sealed class AuditLog(string directory, DataSeal seal, TimeProvider clock) : IDisposable
{
    public const int MaxResults = 500;

    private const string BeforeFormat = "'before-'yyyy-MM-dd'T'HH-mm-ss'Z'";

    public static string DirectoryIn(string dataDirectory) => Path.Combine(dataDirectory, "audit");

    private readonly SemaphoreSlim _writing = new(1, 1);
    private readonly SemaphoreSlim _verifying = new(1, 1);

    // Where the chain ends, found on first use and again after any failed
    // write, since after one nobody knows what reached the disk.
    private Tail? _tail;

    private TaskCompletionSource _recorded = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Dispose()
    {
        _writing.Dispose();
        _verifying.Dispose();
    }

    // Completes when the next entry is on disk. Ask for it before reading, so
    // an entry written in between is never waited for.
    public Task NextRecorded => Volatile.Read(ref _recorded).Task;

    // A reader of the lines as they stand in the files, from the first ever.
    public AuditTail NewTail() => new(directory, seal);

    // Written and flushed to disk before returning, so that a caller who goes
    // on to make the change knows the change is already accounted for.
    public async Task<AuditEntry> RecordAsync(AuditRecord record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);

        await _writing.WaitAsync(ct);
        try
        {
            Tail tail = _tail ?? await FindTailAsync();
            if (tail is { Sequence: > 0, Certain: false })
            {
                WriteNext(tail, new AuditRecord(
                    AuditAction.AuditEndUnknown,
                    new AuditActor(null, AuditActor.DataRelay, null),
                    Detail: $"Nothing says which entry was the last; the log ends at entry {tail.Sequence}."));
            }
            else if (await IsEmptiedAsync(tail))
            {
                // The next entry would have none before it to leave a gap
                // after, and look like the first one left by archiving.
                WriteNext(tail, new AuditRecord(
                    AuditAction.AuditEndMissing,
                    new AuditActor(null, AuditActor.DataRelay, null),
                    Detail: $"Nothing was left of the log, which had reached entry {tail.Sequence}."));
            }

            return WriteNext(_tail ?? tail, record);
        }
        // A key that will not open, or no keeper at all, seals nothing: the
        // change waits like one on a disk that cannot be written.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or PlatformNotSupportedException)
        {
            throw new AuditUnavailableException(ex);
        }
        finally
        {
            _writing.Release();
        }
    }

    private AuditEntry WriteNext(Tail tail, AuditRecord record)
    {
        var entry = new AuditEntry(
            tail.Sequence + 1,
            clock.GetUtcNow(),
            record.Action,
            record.Actor,
            record.Target,
            record.Reason,
            record.Changes,
            record.Detail,
            record.Refers,
            tail.Hash);

        string file = NotBefore(AuditFormat.FileFor(directory, entry.Time), tail.File);
        string line = AuditFormat.SealedLine(seal, file, entry, out string hash);

        // Past the wait, the entry is written whatever happens to the
        // request: half a line would be worse than one nobody waited for.
        // Until the write is known to have worked, nobody knows where the
        // chain ends.
        _tail = null;
        Append(file, file == tail.Unterminated ? "\n" + line : line);
        _tail = new Tail(entry.Sequence, hash, Unterminated: null, file, Certain: true);
        EndOf(_tail).SaveIfPossible(directory, seal);
        Interlocked.Exchange(ref _recorded, new(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
        return entry;
    }

    // Runs setAside with no entry written meanwhile, handing it the move of
    // every month of the log into a folder of its own beside them, which
    // nothing deletes, so the next entry starts a new chain: what a start
    // over needs, the old lines sealed under a key that will not open. The
    // writer is held first, as recording does before it reaches the key, so
    // the two never wait on each other. Null when there was nothing to move.
    // Their key, from a key copy, still opens them where they are.
    public async Task<string?> PutAsideAsync(Action<Action> setAside)
    {
        ArgumentNullException.ThrowIfNull(setAside);

        await _writing.WaitAsync();
        try
        {
            string? place = null;
            setAside(() => place = MoveMonths());
            return place;
        }
        finally
        {
            _tail = null;
            _writing.Release();
        }
    }

    // The entry goes first and the change after it, so no change can happen
    // that the log does not hold. When the change then fails, a second entry
    // says so, pointing back at the first; if even that cannot be written,
    // the change's own failure is the one worth reporting.
    // The change is given the entry, for one that keeps when it was made.
    public async Task RecordAsync(AuditRecord record, Func<AuditEntry, Task> change, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(change);

        AuditEntry entry = await RecordAsync(record, ct);
        try
        {
            await change(entry);
        }
        catch (Exception ex)
        {
            try
            {
                await RecordAsync(new AuditRecord(AuditAction.ChangeFailed, record.Actor, record.Target, Detail: ex.Message, Refers: entry.Sequence), CancellationToken.None);
            }
            catch (AuditUnavailableException)
            {
                // Nothing more can be recorded; the change's failure goes on up.
            }

            throw;
        }
    }

    public Task RecordAsync(AuditRecord record, Func<Task> change, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(change);

        return RecordAsync(record, _ => change(), ct);
    }

    public async Task<T> RecordAsync<T>(AuditRecord record, Func<Task<T>> change, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(change);

        T made = default!;
        await RecordAsync(record, async _ => { made = await change(); }, ct);
        return made;
    }

    // Newest first, each with whether its text still matches its hash, so an
    // entry edited after it was written is marked where it is read. Before
    // pages backwards: pass the next of the previous page to get the entries
    // older than it, read from where that page stopped, a block at a time,
    // so going through the whole log costs what it holds once. One entry
    // more than the page holds is looked for, so a page that ends the log
    // exactly says there is no next one, rather than sending whoever reads it
    // to an empty page.
    public async Task<AuditPage> FindPageAsync(AuditQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);

        int limit = query.PageSize;
        List<AuditFound> found = [];
        AuditCursor? next = null;

        foreach (string file in AuditFormat.Files(directory).Reverse())
        {
            string name = Path.GetFileName(file);
            long? end = query.Before is { } before ? before.EndIn(name) : long.MaxValue;
            if (end is not { } readTo || !query.MayBeIn(AuditFormat.MonthOf(file)))
            {
                continue;
            }

            await using FileStream stream = AuditFormat.OpenToRead(file);
            await foreach (IReadOnlyList<(long Start, string Line)> block in AuditLinesBack.ReadAsync(stream, readTo, ct))
            {
                IReadOnlyList<string?> lines = AuditFormat.Open(seal, file, [.. block.Select(line => line.Line)]);
                for (int index = 0; index < lines.Count; index++)
                {
                    if (AuditFormat.Parse(lines[index])?.ToFound() is { } entry && query.Matches(entry.Entry))
                    {
                        if (found.Count == limit)
                        {
                            return new AuditPage(found, next);
                        }

                        found.Add(entry);
                        next = new AuditCursor(name, block[index].Start);
                    }
                }
            }
        }

        return new AuditPage(found, null);
    }

    // The files and their lengths are taken while holding the writer back,
    // so the newest line is never caught halfway and mistaken for a torn one;
    // the check itself, which opens every line, then runs while entries go
    // on being written, and reads only up to those lengths. One check at a
    // time: each holds a month of the log in memory.
    public async Task<AuditVerification> VerifyAsync(CancellationToken ct)
    {
        await _verifying.WaitAsync(ct);
        try
        {
            return await VerifyInTurnAsync(ct);
        }
        finally
        {
            _verifying.Release();
        }
    }

    private async Task<AuditVerification> VerifyInTurnAsync(CancellationToken ct)
    {
        IReadOnlyList<(string File, long Length)> files;
        AuditEnd? end;
        await _writing.WaitAsync(ct);
        try
        {
            files = [.. AuditFormat.Files(directory).Select(file => (file, new FileInfo(file).Length))];
            end = _tail is { Sequence: > 0 } tail ? EndOf(tail) : AuditEnd.Read(directory, seal);
        }
        finally
        {
            _writing.Release();
        }

        return await AuditVerifier.VerifyAsync(seal, files, end is not null && IsArchived(end) ? null : end, ct);
    }

    // A month gone by moved elsewhere whole, with the last entry in it: what
    // archiving looks like when nothing was recorded since.
    private bool IsArchived(AuditEnd end) =>
        !File.Exists(Path.Combine(directory, end.File))
        && string.CompareOrdinal(end.File, Path.GetFileName(AuditFormat.FileFor(directory, clock.GetUtcNow()))) < 0;

    // Every month moved away, the last one over: a log that holds nothing and
    // yet has lost nothing.
    public bool IsArchivedWhole() => AuditFormat.Files(directory).Count == 0 && AuditEnd.Read(directory, seal) is { } end && IsArchived(end);

    // Looked at before each entry, and in the files rather than in what was
    // written last: the months may be removed while DataRelay runs.
    private async Task<bool> IsEmptiedAsync(Tail tail) =>
        tail.Sequence > 0 && !IsArchived(EndOf(tail)) && (await LastWholeAsync(AuditFormat.Files(directory), unterminated: null)).Sequence == 0;

    private static AuditEnd EndOf(Tail tail) => new(tail.Sequence, tail.Hash, Path.GetFileName(tail.File!));

    // Where the next entry follows: after the last whole one, or after the
    // end kept apart when the log stops short of it. Entries cut off then
    // stay a gap in the chain for good, instead of leaving their numbers to
    // the next ones.
    private async Task<Tail> FindTailAsync()
    {
        IReadOnlyList<string> files = AuditFormat.Files(directory);
        string? unterminated = files.Count > 0 && !EndsWithNewline(files[^1]) ? files[^1] : null;
        Tail last = await LastWholeAsync(files, unterminated);
        return AuditEnd.Read(directory, seal) is not { } end ? last
            : end.Sequence >= last.Sequence ? new Tail(end.Sequence, end.Hash, unterminated, Path.Combine(directory, end.File), Certain: true)
            : last with { Certain = true };
    }

    // The last whole entry, searching back from the end of the newest file, a
    // block at a time, so a start costs the same whatever the month holds; a
    // torn line at the end is stepped over, and the next entry starts on a
    // line of its own.
    private async Task<Tail> LastWholeAsync(IReadOnlyList<string> files, string? unterminated)
    {
        foreach (string file in files.Reverse())
        {
            await using FileStream stream = AuditFormat.OpenToRead(file);
            await foreach (IReadOnlyList<(long Start, string Line)> block in AuditLinesBack.ReadAsync(stream, long.MaxValue, CancellationToken.None))
            {
                if (AuditFormat.Open(seal, file, [.. block.Select(line => line.Line)]).Select(AuditFormat.Parse).FirstOrDefault(line => line is not null) is { } last)
                {
                    return new Tail(last.Sequence, last.Hash, unterminated, file, Certain: false);
                }
            }
        }

        return new Tail(0, AuditFormat.Origin, unterminated, File: null, Certain: false);
    }

    // An entry goes to its month's file, or to the last entry's when the
    // clock reads an earlier month: a computer that starts with its clock in
    // the past, or a clock set back, would otherwise put entries in a file
    // the chain is read before, which verifying takes for tampering and the
    // next start for the end of the log. The entry keeps the time the clock
    // gave.
    private static string NotBefore(string file, string? last) =>
        last is not null && string.CompareOrdinal(file, last) < 0 ? last : file;

    private string? MoveMonths()
    {
        IReadOnlyList<string> files = AuditFormat.Files(directory);
        if (files.Count == 0)
        {
            return null;
        }

        string place = Path.Combine(directory, clock.GetUtcNow().UtcDateTime.ToString(BeforeFormat, CultureInfo.InvariantCulture));
        Directory.CreateDirectory(place);
        foreach (string file in files)
        {
            File.Move(file, Path.Combine(place, Path.GetFileName(file)));
        }

        string end = AuditEnd.FileIn(directory);
        if (File.Exists(end))
        {
            File.Move(end, Path.Combine(place, Path.GetFileName(end)));
        }

        return place;
    }

    private static bool EndsWithNewline(string file)
    {
        using var stream = new FileStream(file, new FileStreamOptions { Mode = FileMode.Open, Access = FileAccess.Read, Share = FileShare.ReadWrite });
        if (stream.Length == 0)
        {
            return true;
        }

        stream.Seek(-1, SeekOrigin.End);
        return stream.ReadByte() == '\n';
    }

    // One write and a flush to the disk itself, not just to the operating
    // system's cache: an entry the caller was told is written has to survive
    // the power going off a moment later.
    private static void Append(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);

        // Unbuffered, so nothing is left to be written after the cut below.
        FileStreamOptions options = PrivateFile.Options(FileMode.Append, FileAccess.Write, FileShare.Read);
        options.BufferSize = 0;
        using var stream = new FileStream(file, options);
        long end = stream.Length;
        try
        {
            stream.Write(Encoding.UTF8.GetBytes(text));
            stream.Flush(flushToDisk: true);
        }
        catch (IOException)
        {
            // Linux writes what still fits on a full disk before refusing the
            // rest. The start of an entry that was refused is no entry, and
            // left there the check would take it for tampering for good. Nor
            // is one the disk took and then failed to keep: whole in the file,
            // it would say for good that a change refused was made.
            stream.SetLength(end);
            throw;
        }
    }

    // Unterminated is a file whose last line was torn, so the next entry
    // written to it has to start on a fresh line; File is the one the last
    // entry is in, null when there is none; Certain, that the end kept apart
    // was there to compare with.
    private sealed record Tail(long Sequence, string Hash, string? Unterminated, string? File, bool Certain);
}
