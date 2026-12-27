using DataRelay.Engine.Secrets;

namespace DataRelay.WebStudio.Common;

// Files that only the account DataRelay runs as has any business reading:
// the users file, the audit log. On Windows the folder's permissions decide,
// since a file there inherits them; on Unix the file is created readable by
// its owner alone, whatever the umask would have allowed.
public static class PrivateFile
{
    public static FileStreamOptions Options(FileMode mode, FileAccess access, FileShare share = FileShare.None)
    {
        var options = new FileStreamOptions { Mode = mode, Access = access, Share = share };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        return options;
    }

    // A file written anew, for its owner alone. Whatever stood at the path is
    // removed first: the mode is set only when a file is created, and a
    // leftover from an interrupted save - perhaps by a version that wrote it
    // for everybody - would otherwise pass its own on.
    public static FileStream CreateNew(string path)
    {
        File.Delete(path);
        return new FileStream(path, Options(FileMode.CreateNew, FileAccess.Write));
    }

    // Written beside the old file, flushed to the disk itself and moved over
    // it, so neither a crash nor the power going off leaves half a file.
    public static void Replace(string path, Action<Stream> write)
    {
        ArgumentNullException.ThrowIfNull(write);

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string pending = path + ".saving";
        try
        {
            using FileStream stream = CreateNew(pending);
            write(stream);
            stream.Flush(flushToDisk: true);
        }
        catch
        {
            // A write the disk refused halfway, full as it may be, leaves no
            // piece of it behind.
            File.Delete(pending);
            throw;
        }

        // A command reading the file for an instant must not fail the save.
        ReplacedFile.Move(pending, path, overwrite: true);
    }
}
