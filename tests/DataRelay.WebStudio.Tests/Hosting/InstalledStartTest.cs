using System.Globalization;
using System.Security.Cryptography;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Hosting;
using DataRelay.WebStudio.StartOver;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

// The installed program, run as a process, on a fresh installation.
public sealed class InstalledStartTest : IDisposable
{
    private const string Started = "Application started";

    private readonly string _root = Directory.CreateTempSubdirectory("datarelay-start-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    // The first start makes the stations' folder it was given and leaves no
    // station out. Risk: a fresh installation reporting its stations' folder
    // left out as unreadable, which reads as a fault where there is none.
    [Fact]
    public async Task AFreshInstallation_HasItsStationsFolder_AndNothingLeftOut()
    {
        var program = new InstalledProgram(_root);

        (_, string output) = await program.RunAsync(Started, input: null, "--no-web");

        Assert.True(Directory.Exists(program.Stations), output);
        Assert.Contains("0 station(s) ready", output, StringComparison.Ordinal);
        Assert.DoesNotContain("left out", output, StringComparison.Ordinal);
    }

    // Every start says where the local channel answers. Risk: whoever runs the
    // terminal's commands not knowing where they reach DataRelay.
    [Fact]
    public async Task EachStart_SaysWhereTheLocalChannelAnswers()
    {
        var program = new InstalledProgram(_root);

        (_, string output) = await program.RunAsync(Started, input: null, "--no-web");

        Assert.Contains("answers on its local channel", output, StringComparison.Ordinal);
    }

    // Every start says first which DataRelay it is, in the words DataRelay
    // --version prints, a start refused for a wrong setting included. Risk: a
    // log sent with a defect that does not tell which version wrote it, or
    // two places that name the same program differently.
    [Fact]
    public async Task EachStart_SaysItsVersion_ARefusedOneIncluded()
    {
        var program = new InstalledProgram(_root);
        (_, string printed) = await program.RunAsync(untilSeen: null, input: null, "--version");

        (_, string started) = await program.RunAsync(Started, input: null, "--no-web");
        program.Set("DATARELAY_PORT", "not a port");
        (int refused, string output) = await program.RunAsync(untilSeen: null, input: null, "--no-web");

        string version = $"DataRelay {printed.Trim()} is starting.";
        Assert.Contains(version, started, StringComparison.Ordinal);
        Assert.Equal(ExitCode.Refused, refused);
        Assert.Contains(version, output, StringComparison.Ordinal);
    }

    // At the start, a folder set aside by starting over longer than it is
    // kept for is deleted, and the deletion is said. Risk: what was kept
    // under a key that will not open staying on the disk for ever.
    [Fact]
    public async Task AtTheStart_AFolderSetAsideLongerThanItIsKept_IsDeleted_AndSaid()
    {
        var program = new InstalledProgram(_root);
        string expired = Path.Combine(new SetAsideFolder(program.Data, TimeProvider.System).Location, "2020-01-01T00-00-00Z");
        Directory.CreateDirectory(expired);

        (_, string output) = await program.RunAsync(Started, input: null, "--no-web");

        Assert.False(Directory.Exists(expired), output);
        Assert.Contains("set aside when DataRelay started over", output, StringComparison.Ordinal);
    }

    // With --no-web nothing listens on the local port; without it the studio
    // answers there. Risk: a studio meant to answer only on its local channel
    // opening a port, or one meant to serve the page serving nothing.
    [Fact]
    public async Task OnlyWithTheWeb_TheStudioAnswersOnItsPort()
    {
        var program = new InstalledProgram(_root);

        await AnswersOnThePortOnlyWithTheWebAsync(program);
    }

    // With a data key that will not open, the page to put the key back or
    // start over is served on the local port, and with --no-web it is not:
    // only the local channel answers. Risk: a studio started without the web
    // opening a port all the same, on the one page served while nothing else
    // can be; or one started with it leaving the person who must put the key
    // back with no page.
    [Fact]
    public async Task OnlyWithTheWeb_AKeyThatWillNotOpen_IsServedOnThePort()
    {
        var program = new InstalledProgram(_root);
        await program.RunAsync(Started, input: null, "--no-web");
        string keyFile = Directory.GetFiles(_root, DataSeal.KeyFileName, SearchOption.AllDirectories).Single();
        await File.WriteAllBytesAsync(keyFile, RandomNumberGenerator.GetBytes(7), Ct);

        await AnswersOnThePortOnlyWithTheWebAsync(program);
    }

    // Asked to listen on the network, the installed program answers there
    // over HTTPS with the certificate it made for itself, and with --no-web
    // nothing listens there. Risk: an installation set up for the plant's
    // network serving nothing on it, or opening that port when started
    // without the web.
    [Fact]
    public async Task OnlyWithTheWeb_TheStudioAnswersOverHttpsWhereItWasAskedToListen()
    {
        var program = new InstalledProgram(_root);
        int port = InstalledProgram.FreePort();
        program.Set(NetworkListening.Variable, "127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture));

        await using (await program.StartAsync(Started, "--no-web"))
        {
            Assert.False(await AnswersOverHttpsAsync(port));
        }

        await using (await program.StartAsync(Started))
        {
            Assert.True(await AnswersOverHttpsAsync(port));
        }
    }

    // Whether the studio answers over HTTPS on the port, with a certificate
    // DataRelay made: the one it makes for itself when none is provided.
    private static async Task<bool> AnswersOverHttpsAsync(int port)
    {
        using var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, certificate, _, _) => certificate?.Subject.StartsWith("CN=DataRelay ", StringComparison.Ordinal) == true
        };
        using var client = new HttpClient(handler);
        client.DefaultRequestHeaders.Add(StudioRequestsOnly.Header, "1");
        try
        {
            using HttpResponseMessage response = await client.GetAsync(new Uri($"https://127.0.0.1:{port.ToString(CultureInfo.InvariantCulture)}/api/access"), Ct);
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    // Started with --no-web, nothing listens on the local port; started
    // without it, the studio answers there.
    private static async Task AnswersOnThePortOnlyWithTheWebAsync(InstalledProgram program)
    {
        await using (await program.StartAsync(Started, "--no-web"))
        {
            Assert.False(await program.AnswersOnPortAsync());
        }

        await using (await program.StartAsync(Started))
        {
            Assert.True(await program.AnswersOnPortAsync());
        }
    }
}
