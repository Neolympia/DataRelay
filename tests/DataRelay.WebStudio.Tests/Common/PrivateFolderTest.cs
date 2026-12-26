using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Tests.Hosting;
using Xunit;

namespace DataRelay.WebStudio.Tests.Common;

// The folders DataRelay keeps its files in, and who else can open them.
public sealed class PrivateFolderTest : IDisposable
{
    private const string OnWindowsOnly = "Windows' folders pass their rules on; elsewhere each file has its own mode.";

    private readonly string _root = Directory.CreateTempSubdirectory("DataRelayFolder").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    // A folder that is not there is made, with those above it, and one that
    // is there is taken as it is: a plant with nothing configured yet starts
    // from an empty folder instead of being refused.
    [Fact]
    public void AMissingFolder_IsMade_AndOneThereIsTaken()
    {
        string folder = Path.Combine(_root, "plant", "stations");

        PrivateFolder.Create(folder);
        PrivateFolder.Create(folder);

        Assert.True(Directory.Exists(folder));
    }

    // On Windows a folder DataRelay makes, and what is made in it, opens to
    // the account it runs as, the administrators and the system alone, even
    // under a folder every account of the computer may change, as a data
    // drive usually is. With the drive's rules, any account could delete the
    // accounts, put an old station back or read the code to start over.
    [Fact]
    [SupportedOSPlatform("windows")]
    public void AFolderMade_IsClosed_EvenUnderOneOpenToAll()
    {
        Assert.SkipWhen(!OperatingSystem.IsWindows(), OnWindowsOnly);
        OpenToUsers(_root);
        string folder = Path.Combine(_root, "plant", "data");

        PrivateFolder.Create(folder);
        string inside = Path.Combine(folder, "users.sealed");
        File.WriteAllText(inside, "accounts");

        Assert.Null(PrivateFolder.OpenTo(folder));
        Assert.Null(PrivateFolder.OpenTo(Path.Combine(_root, "plant")));
        Assert.Empty(OwnAccess.RulesForStrangers(new FileInfo(inside).GetAccessControl(), FileSystemRights.FullControl));
    }

    // On Windows a folder others can open is left as it is and told with who
    // they are, and the commands told with it do close it: tried with the
    // rule inherited from the folder above and with one of the folder's own.
    // A folder closed unasked could shut a backup out; a command that did not
    // work would leave it open for good, the warning taken for noise.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [SupportedOSPlatform("windows")]
    public async Task AFolderOthersCanOpen_IsTold_WithTheCommandsThatCloseIt(bool inherited)
    {
        Assert.SkipWhen(!OperatingSystem.IsWindows(), OnWindowsOnly);
        string folder = Path.Combine(_root, "open data");
        Directory.CreateDirectory(folder);
        OpenToUsers(inherited ? _root : folder);

        PrivateFolder.Create(folder);
        (string who, string commands) = Assert.NotNull(PrivateFolder.OpenTo(folder));

        string users = ((NTAccount)new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null).Translate(typeof(NTAccount))).Value;
        Assert.Equal(users, who);
        using Process run = Process.Start(new ProcessStartInfo("cmd.exe", $"/d /s /c \"{commands}\"") { CreateNoWindow = true, UseShellExecute = false })!;
        await run.WaitForExitAsync(Ct);
        Assert.Equal(0, run.ExitCode);
        Assert.Null(PrivateFolder.OpenTo(folder));
        await File.WriteAllTextAsync(Path.Combine(folder, "still-ours"), "x", Ct);
    }

    // On Windows the installed program, started on a data folder others can
    // open, says so and starts all the same. Not said, nobody would know;
    // refused, an update would leave the plant stopped.
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task AStartOnAnOpenFolder_SaysSo_AndGoesOn()
    {
        Assert.SkipWhen(!OperatingSystem.IsWindows(), OnWindowsOnly);
        var program = new InstalledProgram(_root);
        (_, string closed) = await program.RunAsync("Application started", input: null, "--no-web");
        OpenToUsers(program.Data);

        (_, string open) = await program.RunAsync("Application started", input: null, "--no-web");

        Assert.DoesNotContain("Other accounts can open", closed, StringComparison.Ordinal);
        Assert.Contains($"Other accounts can open {program.Data}", open, StringComparison.Ordinal);
        Assert.Contains("Application started", open, StringComparison.Ordinal);
    }

    [SupportedOSPlatform("windows")]
    private static void OpenToUsers(string folder)
    {
        var info = new DirectoryInfo(folder);
        DirectorySecurity security = info.GetAccessControl();
        security.AddAccessRule(new FileSystemAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
            FileSystemRights.Modify,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Allow));
        info.SetAccessControl(security);
    }
}
