using DataRelay.WebStudio.Commands;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.KeyCopy;
using DataRelay.WebStudio.Snapshot;
using Xunit;

namespace DataRelay.WebStudio.Tests.Commands;

// A file a command sends whole, read before anything is asked.
public sealed class InputFileTest : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("DataRelayInputFile").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static InputKind UpTo(long largest) => new("The snapshot", "a snapshot", largest, _ => true);

    // A file is sent only when its content is of the kind the command asks
    // for: a snapshot, plain or under a password, a key copy, or PEM text
    // with certificates and no private key. Any other is refused with its
    // path and what it should have been. Risk: a path mistyped that sends a
    // private key, or any file the person can read, to whoever answers.
    [Fact]
    public async Task AFileOfAnotherKind_IsRefusedAndNotSent()
    {
        const string Certificate = "-----BEGIN CERTIFICATE-----\nMIIB\n-----END CERTIFICATE-----\n";
        (InputKind Kind, string[] Taken, string[] Refused)[] kinds =
        [
            (InputKind.Snapshot, ["DataRelay snapshot 1\nx", SnapshotFile.PasswordHeader + "x"], ["", "DataRelay snapshot", KeyCopyFile.Header]),
            (InputKind.KeyCopy, [KeyCopyFile.Header + "x"], ["", SnapshotFile.PasswordHeader, Certificate]),
            (InputKind.Certificates, [Certificate, "a note\n" + Certificate + Certificate], ["", "not a certificate", Certificate + "-----BEGIN PRIVATE KEY-----\n", "-----BEGIN EC PRIVATE KEY-----\n" + Certificate]),
        ];

        string file = Path.Combine(_folder, "file");
        foreach ((InputKind kind, string[] taken, string[] others) in kinds)
        {
            foreach (string content in taken)
            {
                await File.WriteAllTextAsync(file, content, Ct);
                Assert.Equal(content.Length, (await InputFile.ReadAsync(file, kind, Ct)).Length);
            }

            foreach (string content in others)
            {
                await File.WriteAllTextAsync(file, content, Ct);
                CommandException refused = await Assert.ThrowsAsync<CommandException>(() => InputFile.ReadAsync(file, kind, Ct));
                Assert.Equal(ExitCode.Refused, refused.ExitCode);
                Assert.Contains($"{file} is not {kind.Description}", refused.Message, StringComparison.Ordinal);
            }
        }
    }

    // A file is read whole when it is as large as the route takes, and
    // refused, with the code of a file that cannot be used and its path, when
    // it is one byte larger: the refusal is made before the file is read, since
    // the route would refuse it after the whole file had been read and sent.
    [Fact]
    public async Task AFileAsLargeAsTheLimit_IsRead_OneByteMoreIsRefused()
    {
        string file = Path.Combine(_folder, "snapshot.drsnap");
        await File.WriteAllBytesAsync(file, new byte[10], Ct);

        byte[] read = await InputFile.ReadAsync(file, UpTo(10), Ct);
        CommandException refused = await Assert.ThrowsAsync<CommandException>(() => InputFile.ReadAsync(file, UpTo(9), Ct));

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

        CommandException missing = await Assert.ThrowsAsync<CommandException>(() => InputFile.ReadAsync(Path.Combine(_folder, "none.drsnap"), UpTo(10), Ct));
        CommandException unreadable;
        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            unreadable = await Assert.ThrowsAsync<CommandException>(() => InputFile.ReadAsync(locked, UpTo(10), Ct));
        }

        Assert.Equal(ExitCode.Refused, missing.ExitCode);
        Assert.Contains("does not exist", missing.Message, StringComparison.Ordinal);
        Assert.Equal(ExitCode.Refused, unreadable.ExitCode);
        Assert.Contains("cannot be read", unreadable.Message, StringComparison.Ordinal);
    }
}
