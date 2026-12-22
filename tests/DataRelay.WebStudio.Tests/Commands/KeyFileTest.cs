using System.Security.AccessControl;
using System.Security.Principal;
using DataRelay.WebStudio.Commands;
using DataRelay.WebStudio.Common;
using Xunit;

namespace DataRelay.WebStudio.Tests.Commands;

// A service account's key read from a file for a command.
public sealed class KeyFileTest : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("DataRelayKeyFile").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // A private file gives its key, without the spaces and the line end an
    // editor or echo leaves around it.
    [Fact]
    public void APrivateFile_GivesItsKey()
    {
        string file = Private("  drk_the-key\n");

        Assert.Equal("drk_the-key", KeyFile.Read(file).Reveal());
    }

    // A key file other accounts can read is refused before the key is sent,
    // and the message says to replace the key: whoever could read it may
    // have it already. On Unix, the group's or everyone's read bit; on
    // Windows, a rule that lets another account read it or change who may,
    // inherited ones included, as a file in a shared folder gets.
    [Fact]
    public void AFileOthersRead_IsRefused()
    {
        string readable = Private("drk_the-key");
        string changeable = Private("drk_the-key");
        if (OperatingSystem.IsWindows())
        {
            foreach ((string file, FileSystemRights rights) in new[] { (readable, FileSystemRights.Read), (changeable, FileSystemRights.ChangePermissions) })
            {
                var info = new FileInfo(file);
                FileSecurity security = info.GetAccessControl();
                security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), rights, AccessControlType.Allow));
                info.SetAccessControl(security);
            }
        }
        else
        {
            File.SetUnixFileMode(readable, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead);
            File.SetUnixFileMode(changeable, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.OtherWrite);
        }

        Assert.All([readable, changeable], file =>
        {
            CommandException refused = Assert.Throws<CommandException>(() => KeyFile.Read(file));
            Assert.Equal(ExitCode.Refused, refused.ExitCode);
            Assert.Contains("revoke the key", refused.Message, StringComparison.Ordinal);
        });
    }

    // A missing, empty or overlong file is refused with the usage's code,
    // never sent as a key.
    [Fact]
    public void AFileWithoutAKey_IsRefused()
    {
        string[] files = [Path.Combine(_folder, "missing.key"), Private("  \n"), Private(new string('k', 5000))];

        Assert.All(files, file => Assert.Equal(ExitCode.Refused, Assert.Throws<CommandException>(() => KeyFile.Read(file)).ExitCode));
    }

    // A key file of exactly the longest a key file may be is read, and the
    // refusal of an overlong one starts one byte past it. A bound that took a
    // key of that length for too long would turn away a file the documentation
    // allows.
    [Fact]
    public void AFileAsLongAsTheLimit_IsRead()
    {
        string file = Private(new string('k', 4096));

        Assert.Equal(4096, KeyFile.Read(file).Reveal().Length);
        Assert.Equal(ExitCode.Refused, Assert.Throws<CommandException>(() => KeyFile.Read(Private(new string('k', 4097)))).ExitCode);
    }

    // A key file that is there but cannot be read (held open by another
    // program) is refused with the code of a file that cannot be used and a
    // message saying it cannot be read, not that it does not exist: the person
    // would look for a file that is in its place.
    [Fact]
    public void AFileHeldOpenByAnotherProgram_IsRefusedAsUnreadable()
    {
        string file = Private("drk_the-key");

        CommandException refused;
        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            refused = Assert.Throws<CommandException>(() => KeyFile.Read(file));
        }

        Assert.Equal(ExitCode.Refused, refused.ExitCode);
        Assert.Contains("cannot be read", refused.Message, StringComparison.Ordinal);
    }

    // A file in the test's own folder, which on Windows inherits the
    // profile's private rules.
    private string Private(string content)
    {
        string file = Path.Combine(_folder, $"{Guid.NewGuid():N}.key");
        File.WriteAllText(file, content);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        return file;
    }
}
