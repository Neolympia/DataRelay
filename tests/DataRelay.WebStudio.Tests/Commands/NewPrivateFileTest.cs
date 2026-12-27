using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using DataRelay.WebStudio.Commands;
using DataRelay.WebStudio.Common;
using Xunit;

namespace DataRelay.WebStudio.Tests.Commands;

// The files a command writes out: an API key, a snapshot, a key copy.
public sealed class NewPrivateFileTest : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("DataRelayNewFile").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // A file a command makes is private from its first byte, as KeyFile.Read
    // wants a key's, even in a folder every account reads (on Windows a rule
    // inherited by what is made there; on Unix the umask's read bits for the
    // group and the others); and a file already there is refused, left as it
    // was. A key or a copy of the installation written into a file that
    // inherits the folder's readers would be read by them before anyone
    // noticed; one written over another file could throw away a key in use
    // or the only copy.
    [Fact]
    public void AFileMadeNew_IsPrivate_EvenInAFolderOthersRead()
    {
        string shared = Path.Combine(_folder, "shared");
        Directory.CreateDirectory(shared);
        if (OperatingSystem.IsWindows())
        {
            var folder = new DirectoryInfo(shared);
            DirectorySecurity security = folder.GetAccessControl();
            security.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
                FileSystemRights.Read,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));
            folder.SetAccessControl(security);
        }

        string made = Path.Combine(shared, "new.key");
        string there = Path.Combine(shared, "there.key");
        File.WriteAllText(there, "drk_in-use");

        using (NewPrivateFile.Create(made, "The key file").Stream)
        {
        }

        Assert.Null(KeyFile.WhoElseReads(made));
        Assert.Equal(ExitCode.Refused, Assert.Throws<CommandException>(() => NewPrivateFile.Create(there, "The key file")).ExitCode);
        Assert.Equal("drk_in-use", File.ReadAllText(there));
    }

    // A file filled with what DataRelay made holds it whole; when DataRelay
    // refuses, the file made for it goes again and the refusal comes out as
    // it was, its code included. The file is made before DataRelay is asked,
    // so nothing is made that could not be kept, and an empty file left
    // behind would be taken for a copy.
    [Fact]
    public async Task AFileFilled_HoldsWhatWasMade_OrGoesWithTheRefusal()
    {
        string kept = Path.Combine(_folder, "kept.drsnap");
        string refused = Path.Combine(_folder, "refused.drsnap");
        var refusal = new CommandException(ExitCode.Declined, "No.", "snapshot.busy");

        await NewPrivateFile.FillAsync(kept, "The snapshot file", () => Task.FromResult<byte[]>([1, 2, 3]), Ct);
        CommandException thrown = await Assert.ThrowsAsync<CommandException>(() => NewPrivateFile.FillAsync(refused, "The snapshot file", () => throw refusal, Ct));

        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(kept, Ct));
        Assert.Same(refusal, thrown);
        Assert.False(File.Exists(refused));
    }

    // A file that has to go is deleted where it was made, and nowhere else: a
    // folder put in the place of its own meanwhile, which leads to another
    // with a file of the same name, keeps that file, and the command says the
    // one it made was left. Tried with the folder's name given to a link while
    // DataRelay is being asked. Risk: an administrator's command, run in a
    // folder another account controls, deleting any file that account likes.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFileThatHasToGo_IsNeverSoughtThroughALinkPutThereMeanwhile(bool linkBefore)
    {
        string real = Directory.CreateDirectory(Path.Combine(_folder, "real")).FullName;
        string victims = Directory.CreateDirectory(Path.Combine(_folder, "victims")).FullName;
        string given = Path.Combine(_folder, "given");
        await File.WriteAllTextAsync(Path.Combine(victims, "copy.drsnap"), "somebody's", Ct);
        if (linkBefore)
        {
            Link(given, real);
        }
        else
        {
            Directory.CreateDirectory(given);
        }

        CommandException refused = await Assert.ThrowsAsync<CommandException>(() => NewPrivateFile.FillAsync(Path.Combine(given, "copy.drsnap"), "The snapshot file", () =>
        {
            if (linkBefore)
            {
                Directory.Delete(given);
            }
            else if (OperatingSystem.IsWindows())
            {
                // The system keeps a folder with an open file in its place.
                Assert.ThrowsAny<IOException>(() => Directory.Move(given, given + ".moved"));
                throw new CommandException(ExitCode.Declined, "No.");
            }
            else
            {
                Directory.Move(given, given + ".moved");
            }

            Link(given, victims);
            throw new CommandException(ExitCode.Declined, "No.");
        }, Ct));

        Assert.Equal("somebody's", await File.ReadAllTextAsync(Path.Combine(victims, "copy.drsnap"), Ct));
        Assert.Empty(Directory.GetFiles(real));
        Assert.Equal(!linkBefore && !OperatingSystem.IsWindows(), refused.Message.Contains("Delete ", StringComparison.Ordinal));
    }

    // A junction on Windows, which any account may make.
    private static void Link(string at, string to)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(at, to);
            return;
        }

        using Process made = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", at, to]) { CreateNoWindow = true, RedirectStandardOutput = true })!;
        made.WaitForExit();
        Assert.Equal(0, made.ExitCode);
    }

    // A refusal from DataRelay before it made anything keeps its exit code,
    // its code and its message, and names the file the command could not
    // remove; with every file removed, or a failure that is not a refusal,
    // nothing is added. Risk: an empty file left behind with nobody told,
    // which a second try then refuses as already there.
    [Fact]
    public void ARefusalThatLeavesAFile_NamesIt()
    {
        var refused = new CommandException(ExitCode.Declined, "Not a service account.", "users.notService");

        CommandException? named = NewPrivateFile.Naming(refused, " Delete key.txt, which is empty.");

        Assert.NotNull(named);
        Assert.Equal((ExitCode.Declined, "users.notService", "Not a service account. Delete key.txt, which is empty."), (named.ExitCode, named.Code, named.Message));
        Assert.Null(NewPrivateFile.Naming(refused, ""));
        Assert.Null(NewPrivateFile.Naming(new IOException("lost"), " Delete key.txt, which is empty."));
    }
}
