using DataRelay.WebStudio.StartOver;
using Xunit;

namespace DataRelay.WebStudio.Tests.StartOver;

public sealed class StartOverCodeTest : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("datarelay-code-").FullName;

    // Only the code now in the file matches, whatever its case and the spaces
    // around it: refused are a wrong one, an empty one, none, the one written
    // before the last start, and any once the file is gone. A code guessed, or
    // read once and kept, would let anyone at the computer start DataRelay over
    // and create its first account.
    [Fact]
    public void OnlyTheCodeNowInTheFile_Matches()
    {
        var code = new StartOverCode(_root);
        Assert.False(code.Matches("ABCDE-FGHJK"));
        code.WriteNew();
        string before = File.ReadAllText(code.Location);
        code.WriteNew();
        string current = File.ReadAllText(code.Location);

        Assert.NotEqual(before, current);
        Assert.True(code.Matches($"  {current.ToLowerInvariant()} "));
        Assert.False(code.Matches(before));
        Assert.False(code.Matches(current[..^1]));
        Assert.False(code.Matches(string.Empty));
        Assert.False(code.Matches(null));

        code.Remove();
        Assert.False(File.Exists(code.Location));
        Assert.False(code.Matches(current));
    }

    // On Unix the file is readable and writable by its owner alone, whatever
    // the umask. Anyone who could read it could start DataRelay over.
    [Fact]
    public void TheFile_IsForItsOwnerAlone()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix file modes do not apply on Windows; the data folder's permissions decide there.");
        var code = new StartOverCode(_root);

        code.WriteNew();

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(code.Location));
        }
    }

    // Removing the code where the data folder does not exist yet does nothing:
    // every start without a lost key removes it, and the very first start of an
    // installation, before anything made the folder, would otherwise crash.
    [Fact]
    public void RemovingWithNoDataFolder_DoesNothing()
    {
        var code = new StartOverCode(Path.Combine(_root, "not-made-yet"));

        code.Remove();

        Assert.False(File.Exists(code.Location));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
