using DataRelay.WebStudio.Commands;
using DataRelay.WebStudio.Common;
using Xunit;

namespace DataRelay.WebStudio.Tests.Commands;

// A file a command sends whole, read before anything is asked.
public sealed class InputFileTest : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("DataRelayInputFile").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // A file is read whole when it is as large as the route takes, and
    // refused, with the code of a file that cannot be used and its path, when
    // it is one byte larger: the refusal is made before the file is read, since
    // the route would refuse it after the whole file had been read and sent.
    [Fact]
    public async Task AFileAsLargeAsTheLimit_IsRead_OneByteMoreIsRefused()
    {
        string file = Path.Combine(_folder, "snapshot.drsnap");
        await File.WriteAllBytesAsync(file, new byte[10], Ct);

        byte[] read = await InputFile.ReadAsync(file, "The snapshot", 10, Ct);
        CommandException refused = await Assert.ThrowsAsync<CommandException>(() => InputFile.ReadAsync(file, "The snapshot", 9, Ct));

        Assert.Equal(10, read.Length);
        Assert.Equal(ExitCode.Refused, refused.ExitCode);
        Assert.Contains("larger than DataRelay takes", refused.Message, StringComparison.Ordinal);
        Assert.Contains(file, refused.Message, StringComparison.Ordinal);
    }

    // A file that is not there is refused as missing and one that is there but
    // cannot be read (held open by another program) as unreadable, each with
    // the code of a file that cannot be used and the path: a person told a
    // file is missing when it is only locked would look for it in vain.
    [Fact]
    public async Task AMissingFile_IsToldMissing_AndALockedOneUnreadable()
    {
        string locked = Path.Combine(_folder, "locked.drsnap");
        await File.WriteAllBytesAsync(locked, [1], Ct);

        CommandException missing = await Assert.ThrowsAsync<CommandException>(() => InputFile.ReadAsync(Path.Combine(_folder, "none.drsnap"), "The snapshot", 10, Ct));
        CommandException unreadable;
        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            unreadable = await Assert.ThrowsAsync<CommandException>(() => InputFile.ReadAsync(locked, "The snapshot", 10, Ct));
        }

        Assert.Equal(ExitCode.Refused, missing.ExitCode);
        Assert.Contains("does not exist", missing.Message, StringComparison.Ordinal);
        Assert.Equal(ExitCode.Refused, unreadable.ExitCode);
        Assert.Contains("cannot be read", unreadable.Message, StringComparison.Ordinal);
    }
}
