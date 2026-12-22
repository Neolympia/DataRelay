using System.Security.Cryptography;
using System.Text;

namespace DataRelay.WebStudio.Common;

// Where the local channel of a data folder is: a named pipe on Windows, a Unix
// socket elsewhere. Shared by DataRelay, which listens there, and the
// terminal's commands, which find the DataRelay of the folder they are given
// there; two installations on one machine never meet.
public sealed class ChannelAddress
{
    public const string FolderName = "channel";
    private const string SocketName = "datarelay.sock";

    private ChannelAddress(string dataDirectory, string name, string? folder)
    {
        DataDirectory = dataDirectory;
        Name = name;
        Folder = folder;
    }

    public string DataDirectory { get; }

    // The pipe's name on Windows, the socket's path elsewhere.
    public string Name { get; }

    // The socket's own folder, which only the account DataRelay runs as may
    // enter; none on Windows.
    public string? Folder { get; }

    // What a log line or a message says to find it.
    public string Description => Folder is null ? $@"the named pipe \\.\pipe\{Name}" : $"the socket {Name}";

    public static ChannelAddress Of(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataDirectory));
        if (OperatingSystem.IsWindows())
        {
            // Pipes share one namespace on the machine and their names cannot
            // hold a path; a digest of the folder, as Windows compares paths,
            // tells one installation from another.
            byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes(full.ToUpperInvariant()));
            return new ChannelAddress(full, $"DataRelay-{Convert.ToHexStringLower(digest, 0, 16)}", null);
        }

        string folder = Path.Combine(full, FolderName);
        return new ChannelAddress(full, Path.Combine(folder, SocketName), folder);
    }
}
