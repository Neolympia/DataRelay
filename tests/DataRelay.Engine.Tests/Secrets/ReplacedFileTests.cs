using System.Diagnostics;
using DataRelay.Engine.Secrets;
using Xunit;

namespace DataRelay.Engine.Tests.Secrets;

public sealed class ReplacedFileTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("datarelay-replaced-").FullName;

    private string File => Path.Combine(_root, "a.sealed");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // A save that finds the file open by a reader, as File.ReadAllBytes opens
    // it, succeeds once the reader closes it, with the new content and nothing
    // left beside it. Tried with a reader that lets go after 100 ms, from a
    // thread of its own so a busy thread pool cannot delay it. Risk: on
    // Windows a station, an account or a lockout saved while another request
    // reads it fails, and the change is lost with an error nobody can explain.
    [Fact]
    public async Task Write_WhileAReaderHoldsTheFile_SucceedsOnceItLetsGo()
    {
        System.IO.File.WriteAllBytes(File, [1]);
        using var reader = new FileStream(File, FileMode.Open, FileAccess.Read, FileShare.Read);
        var letGo = new Thread(() =>
        {
            Thread.Sleep(100);
            reader.Dispose();
        });
        letGo.Start();

        ReplacedFile.Write(File, [2]);
        letGo.Join();

        Assert.Equal([2], await System.IO.File.ReadAllBytesAsync(File, Ct));
        Assert.Equal([File], Directory.GetFiles(_root));
    }

    // A reader that never lets go makes the save fail with the move's own
    // error once the wait allowed has gone by; the file keeps its old content
    // and nothing is left beside it. Windows only: elsewhere a replace does
    // not wait for readers. Risk: a save that waits forever on a file somebody
    // keeps open, holding its caller's lock, or that leaves a copy behind at
    // every failure.
    [Fact]
    public void Write_WhileAReaderNeverLetsGo_FailsAfterTheWait()
    {
        Assert.SkipWhen(!OperatingSystem.IsWindows(), "Only Windows refuses to replace a file that is open.");
        System.IO.File.WriteAllBytes(File, [1]);
        using var reader = new FileStream(File, FileMode.Open, FileAccess.Read, FileShare.Read);
        long started = Stopwatch.GetTimestamp();

        Assert.Throws<UnauthorizedAccessException>(() => ReplacedFile.Write(File, [2]));

        Assert.InRange(Stopwatch.GetElapsedTime(started), ReplacedFile.BusyFor, ReplacedFile.BusyFor * 5);
        reader.Dispose();
        Assert.Equal([1], System.IO.File.ReadAllBytes(File));
        Assert.Equal([File], Directory.GetFiles(_root));
    }

    // Writing a new file succeeds only where nothing is there yet, and says
    // so; a file already there keeps its content, with nothing left beside
    // it. Risk: two processes making the first data key at once, the loser
    // overwriting the winner's key, so what the winner sealed never opens
    // again, or leaving its pending copy in the data folder.
    [Fact]
    public void WriteNew_WritesOnlyWhereNothingIs()
    {
        Assert.True(ReplacedFile.WriteNew(File, [1]));
        Assert.False(ReplacedFile.WriteNew(File, [2]));

        Assert.Equal([1], System.IO.File.ReadAllBytes(File));
        Assert.Equal([File], Directory.GetFiles(_root));
    }

    // The copy a crash left beside a file goes at the next save of that file,
    // unless it is so recent that another save may be writing it; another
    // file's is left alone. Risk: a copy of the data key's file that a
    // password turned off since still opens.
    [Fact]
    public void Write_DropsTheCopyACrashLeft_ButNotOneBeingWritten()
    {
        string left = $"{File}.0123.saving";
        string recent = $"{File}.4567.saving";
        string others = Path.Combine(_root, "b.sealed.0123.saving");
        foreach (string copy in new[] { left, recent, others })
        {
            System.IO.File.WriteAllBytes(copy, [9]);
        }

        System.IO.File.SetLastWriteTimeUtc(left, DateTime.UtcNow - (2 * ReplacedFile.LeftBehindAfter));
        System.IO.File.SetLastWriteTimeUtc(others, DateTime.UtcNow - (2 * ReplacedFile.LeftBehindAfter));

        ReplacedFile.Write(File, [1]);

        Assert.Equal([File, recent, others], Directory.GetFiles(_root).Order(StringComparer.Ordinal));
    }

    // At a start every copy a crash left beside the file goes, however young,
    // even one written before the computer's clock was set back, and nothing
    // else does. Risk: the data key's copy without the passwords
    // it is kept under, left by a crash while they were turned off, staying on
    // the disk until the key's file is next written, which may be never.
    [Fact]
    public void AtAStart_EveryCopyACrashLeft_IsDropped()
    {
        string others = Path.Combine(_root, "b.sealed.0123.saving");
        System.IO.File.WriteAllBytes(File, [1]);
        string left = $"{File}.4567.saving";
        System.IO.File.WriteAllBytes(left, [9]);
        System.IO.File.SetLastWriteTimeUtc(left, DateTime.UtcNow.AddHours(1));
        System.IO.File.WriteAllBytes(others, [9]);

        ReplacedFile.DropWhatACrashLeft(File);

        Assert.Equal([File, others], Directory.GetFiles(_root).Order(StringComparer.Ordinal));
    }

    // On Unix a file that is replaced keeps the permissions it had. Tried with
    // one its owner alone may read. Risk: a private key made for DataRelay's
    // account alone becoming readable by every account of the computer the
    // first time it is saved again.
    [Fact]
    public void Write_KeepsThePermissionsOfTheFileItReplaces()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows files take their folder's permissions.");
        if (!OperatingSystem.IsWindows())
        {
            System.IO.File.WriteAllBytes(File, [1]);
            System.IO.File.SetUnixFileMode(File, UnixFileMode.UserRead | UnixFileMode.UserWrite);

            ReplacedFile.Write(File, [2]);

            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, System.IO.File.GetUnixFileMode(File));
        }
    }

    // On Unix a file written for the first time is its owner's alone. Risk:
    // the data key, or the accounts, readable by every account of a computer
    // where DataRelay is started by hand, with the usual umask.
    [Fact]
    public void Write_MakesANewFileItsOwnersAlone()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows files take their folder's permissions.");
        if (!OperatingSystem.IsWindows())
        {
            ReplacedFile.Write(File, [1]);

            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, System.IO.File.GetUnixFileMode(File));
        }
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
