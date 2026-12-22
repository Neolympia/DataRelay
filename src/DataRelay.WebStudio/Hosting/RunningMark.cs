using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Hosting;

// A file in the data folder that a running studio holds open, alone, for its
// whole life. Two processes on one folder would each extend the audit log's
// chain from where they think it ends. Every command reaches the folder
// through the studio that holds it, over its local channel, so only a second
// studio is ever kept out.
public sealed class RunningMark : IDisposable
{
    private const string FileName = "running.lock";

    private readonly FileStream _stream;

    private RunningMark(FileStream stream) => _stream = stream;

    // Held until the studio ends. Throws IOException when another studio
    // holds it, and UnauthorizedAccessException when this account cannot
    // open it.
    public static RunningMark TakeForStudio(string dataDirectory)
    {
        Directory.CreateDirectory(dataDirectory);
        return new RunningMark(new FileStream(PathIn(dataDirectory), PrivateFile.Options(FileMode.OpenOrCreate, FileAccess.ReadWrite)));
    }

    // Why the mark could not be taken: out of this account's reach, or most
    // likely held by another studio, though a disk that cannot be written
    // fails the same way; the reason says which.
    public static string NotTaken(string dataDirectory, Exception why) => why is UnauthorizedAccessException
        ? $"{PathIn(dataDirectory)} cannot be opened by the account this runs as: run DataRelay as its own account, as the guide shows ({why.Message})."
        : $"{PathIn(dataDirectory)} could not be taken: another DataRelay may run on this data folder; stop it first ({why.Message}).";

    public void Dispose() => _stream.Dispose();

    private static string PathIn(string dataDirectory) => Path.Combine(dataDirectory, FileName);
}
