namespace DataRelay.WebStudio.Common;

// Where the local channel of a data folder is found: in a folder of its own
// inside it, the socket itself on Unix, and on Windows, whose pipes share one
// namespace on the machine, a file that names the pipe (ChannelPipe). Shared
// by DataRelay, which listens there, and the terminal's commands, which find
// the DataRelay of the folder they are given there; two installations on one
// machine never meet.
public sealed class ChannelAddress
{
    public const string FolderName = "channel";
    private const string SocketName = "datarelay.sock";
    private const string PipeFileName = "datarelay.pipe";

    private ChannelAddress(string folder)
    {
        Folder = folder;
        Place = Path.Combine(folder, OperatingSystem.IsWindows() ? PipeFileName : SocketName);
    }

    public string Folder { get; }

    // The socket's path, or the path of the file that names the pipe.
    public string Place { get; }

    // What a log line or a message says to find it.
    public string Description => OperatingSystem.IsWindows() ? $"the named pipe that {Place} names" : $"the socket {Place}";

    public static ChannelAddress Of(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        return new ChannelAddress(Path.Combine(Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataDirectory)), FolderName));
    }
}
