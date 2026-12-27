using System.Diagnostics;

namespace DataRelay.Engine.Secrets;

public static class ReplacedFile
{
    // On Windows a file cannot be replaced while anybody has it open, even for
    // the few milliseconds a read of a sealed file takes, so a save that meets
    // a reader tries again for a while before it fails. Elsewhere a replace
    // never waits for readers, and a failure is a real one.
    internal static readonly TimeSpan BusyFor = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan BusyStep = TimeSpan.FromMilliseconds(20);

    // Written beside the old one, flushed to the disk itself and moved over
    // it, so neither a crash nor the power going off leaves half a file; the
    // name is unique so two saves at once do not trip on each other. The
    // folder's permissions decide who may read it, and on Unix a file already
    // there keeps its own too.
    public static void Write(string file, byte[] content)
    {
        string pending = Pending(file, content);
        try
        {
            Move(pending, file, overwrite: true);
        }
        catch
        {
            // A save that failed leaves nothing beside the file it meant to replace.
            File.Delete(pending);
            throw;
        }
    }

    // A file moved, waiting for whoever has it open for a moment.
    internal static void Move(string from, string to, bool overwrite)
    {
        long started = Stopwatch.GetTimestamp();
        while (true)
        {
            try
            {
                File.Move(from, to, overwrite);
                return;
            }
            catch (Exception e) when (MayBeBusy(e) && OperatingSystem.IsWindows() && Stopwatch.GetElapsedTime(started) < BusyFor)
            {
                // Callers save from synchronous code, some inside a lock,
                // so there is no await to yield to.
#pragma warning disable RS0030 // See the comment above
                Thread.Sleep(BusyStep);
#pragma warning restore RS0030
            }
        }
    }

    // A file or folder that is not there will not appear by waiting.
    private static bool MayBeBusy(Exception e) =>
        e is UnauthorizedAccessException or (IOException and not FileNotFoundException and not DirectoryNotFoundException);

    // The same, but only if nothing is there yet; false when something was.
    internal static bool WriteNew(string file, byte[] content)
    {
        string pending = Pending(file, content);
        try
        {
            File.Move(pending, file, overwrite: false);
            return true;
        }
        catch (IOException) when (File.Exists(file))
        {
            File.Delete(pending);
            return false;
        }
    }

    // A crash between the write and the move leaves the copy beside the file,
    // where it would outlive what it holds: a password of the data key turned
    // off since would still open that copy. One younger than this may be
    // another save at work.
    internal static readonly TimeSpan LeftBehindAfter = TimeSpan.FromMinutes(1);

    // Every copy left beside a file, however young: for a start, when nobody
    // else can be saving it.
    public static void DropWhatACrashLeft(string file)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);
        if (Directory.GetParent(Path.GetFullPath(file)) is { Exists: true } folder)
        {
            DropWhatACrashLeft(file, folder, TimeSpan.Zero);
        }
    }

    private static void DropWhatACrashLeft(string file, DirectoryInfo folder, TimeSpan olderThan)
    {
        foreach (FileInfo left in folder.EnumerateFiles($"{Path.GetFileName(file)}.*{PendingMark}"))
        {
            try
            {
                if (olderThan == TimeSpan.Zero || left.LastWriteTimeUtc < DateTime.UtcNow - olderThan)
                {
                    left.Delete();
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Held by a backup or an antivirus: the next save tries again.
            }
        }
    }

    private const string PendingMark = ".saving";

    private static string Pending(string file, byte[] content)
    {
        DropWhatACrashLeft(file, Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!), LeftBehindAfter);
        string pending = $"{file}.{Guid.NewGuid():N}{PendingMark}";
        try
        {
            var options = new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
                Options = FileOptions.WriteThrough
            };
            if (!OperatingSystem.IsWindows())
            {
                // A new one is its account's alone, whatever the umask of
                // whoever started DataRelay.
                options.UnixCreateMode = File.Exists(file) ? File.GetUnixFileMode(file) : UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            using var stream = new FileStream(pending, options);
            stream.Write(content);
            stream.Flush(flushToDisk: true);
        }
        catch
        {
            // A write the disk refused halfway, full as it may be, leaves no
            // piece of it behind.
            File.Delete(pending);
            throw;
        }

        return pending;
    }
}
