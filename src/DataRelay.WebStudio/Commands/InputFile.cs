using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Commands;

// A file a command sends to DataRelay whole, as the page uploads it: read
// before any secret is asked, so nobody types a password for a file that is
// not there, and refused past the largest the route takes, which it would
// refuse after the whole file had been read and sent.
public static class InputFile
{
    // The largest file a route whose body holds at most maxBodyBytes takes:
    // the file goes in base64, four characters for every three bytes.
    public static long LargestFor(long maxBodyBytes) => maxBodyBytes / 4 * 3;

    // What names the file in a refusal ("The snapshot").
    public static async Task<byte[]> ReadAsync(string path, string what, long largest, CancellationToken cancel)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string full = Path.GetFullPath(path);
        try
        {
            if (new FileInfo(full).Length > largest)
            {
                throw new CommandException(ExitCode.Refused, $"{what} {full} is larger than DataRelay takes.");
            }

            return await File.ReadAllBytesAsync(full, cancel);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new CommandException(ExitCode.Refused, $"{what} {full} does not exist.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new CommandException(ExitCode.Refused, $"{what} {full} cannot be read: {exception.Message}");
        }
    }
}
