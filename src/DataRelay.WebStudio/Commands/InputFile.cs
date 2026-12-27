using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Commands;

// A file a command sends to DataRelay whole, as the page uploads it: read
// before any secret is asked, so nobody types a password for a file that is
// not there, and refused past the largest the route takes, which it would
// refuse after the whole file had been read and sent. A file that is not of
// the kind asked for is refused here too, without being sent: a path mistyped
// may name a private key, or anything else the person can read.
public static class InputFile
{
    public static async Task<byte[]> ReadAsync(string path, InputKind kind, CancellationToken cancel)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(kind);
        string full = Path.GetFullPath(path);
        try
        {
            if (new FileInfo(full).Length > kind.Largest)
            {
                throw new CommandException(ExitCode.Refused, $"{kind.Name} {full} is larger than DataRelay takes.");
            }

            byte[] content = await File.ReadAllBytesAsync(full, cancel);
            return kind.IsOne(content) ? content : throw new CommandException(ExitCode.Refused, $"{full} is not {kind.Description}; nothing was sent.");
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new CommandException(ExitCode.Refused, $"{kind.Name} {full} does not exist.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new CommandException(ExitCode.Refused, $"{kind.Name} {full} cannot be read: {exception.Message}");
        }
    }
}
