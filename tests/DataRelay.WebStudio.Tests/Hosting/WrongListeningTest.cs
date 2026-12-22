using DataRelay.WebStudio.Hosting;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

// The installed program, run as a process, with a variable of where to
// listen that cannot be understood.
public sealed class WrongListeningTest : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("datarelay-listening-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    // A port or a network address that cannot be understood stops the start
    // with --no-web too, naming the variable, though without the web nothing
    // listens. Risk: a mistake in the installation that goes unseen while the
    // studio runs without the page, and stops the first start with it.
    [Theory]
    [InlineData(LocalListening.Variable, "not-a-port")]
    [InlineData(NetworkListening.Variable, "not-an-address")]
    public async Task AWrongVariable_StopsTheStart_WithoutTheWebToo(string variable, string value)
    {
        var program = new InstalledProgram(_root);
        program.Set(variable, value);

        (int exitCode, string output) = await program.RunAsync(untilSeen: null, input: null, "--no-web");

        Assert.True(exitCode != 0, output);
        Assert.Contains(variable, output, StringComparison.Ordinal);
    }

    // Whether the data key's pages are also on the network is read only with
    // the web: there a value that cannot be understood stops the start,
    // naming the variable; with --no-web, which serves no page, it is not
    // read. Risk: a mistake that leaves the key's pages somewhere nobody
    // meant, guessed at instead of said.
    [Fact]
    public async Task AWrongKeyPagesVariable_StopsTheStart_OnlyWithTheWeb()
    {
        var program = new InstalledProgram(_root);
        program.Set(KeyPages.Variable, "perhaps");

        (int exitCode, string output) = await program.RunAsync(untilSeen: null, input: null);
        (_, string withoutWeb) = await program.RunAsync("Application started", input: null, "--no-web");

        Assert.True(exitCode != 0, output);
        Assert.Contains(KeyPages.Variable, output, StringComparison.Ordinal);
        Assert.Contains("Application started", withoutWeb, StringComparison.Ordinal);
    }
}
