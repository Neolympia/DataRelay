using DataRelay.WebStudio.Hosting;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

// The installed program, run as a process, on a data folder another studio
// holds: what Program.cs does with the running mark, which no test of
// RunningMark alone can see.
public sealed class DataFolderHeldTest : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("datarelay-held-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    // While a studio holds the data folder, a second studio exits 2 naming
    // the mark, and keeps nothing. Two processes on one folder would each
    // extend the audit log's chain from where they think it ends.
    [Fact]
    public async Task WhileAStudioHoldsTheFolder_ASecondDoesNotStart()
    {
        var program = new InstalledProgram(_root);

        using (RunningMark.TakeForStudio(program.Data))
        {
            (int exitCode, string output) = await program.RunAsync(untilSeen: null, input: null);

            Assert.True(exitCode == 2, output);
            Assert.Contains("running.lock could not be taken", output, StringComparison.Ordinal);
        }

        Assert.Equal(["running.lock"], Directory.GetFileSystemEntries(program.Data).Select(Path.GetFileName));
    }
}
