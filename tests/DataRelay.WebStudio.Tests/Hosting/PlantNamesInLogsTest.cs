using System.Security.Cryptography;
using DataRelay.Engine.Secrets;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

// The installed program, run as a process, on an installation that holds a
// station and its credential, put in with the terminal's commands.
public sealed class PlantNamesInLogsTest : IDisposable
{
    private const string Station = "PressaNord7";
    private const string PlcHost = "plc-nord-7.plant";
    private const string Transaction = "CollaudoNord";
    private const string Procedure = "MagazzinoNord";
    private const string SqlServer = "sql-nord.plant";
    private const string Database = "ArchivioNord";
    private const string Account = "Founder";
    private const string Password = "a sentence long enough to be a password";

    private readonly string _root = Directory.CreateTempSubdirectory("datarelay-plant-names-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    // With a data key that will not open, nothing DataRelay writes while it
    // starts and serves the page to start over names the plant: no station,
    // PLC, transaction, procedure, SQL server or database. Tried with a
    // station imported and its credential set with the terminal's commands
    // into the program running under a working key, the program then stopped
    // and the key overwritten, and every line of output read until the key is
    // reported unreadable and two seconds past it. Risk: with the key broken
    // the logs stay in the clear, so whoever breaks it on purpose would read
    // the plant there.
    [Fact]
    public async Task WithABrokenKey_NothingWrittenNamesThePlant()
    {
        var program = new InstalledProgram(_root);
        await InstallThePlantAsync(program);

        string keyFile = Directory.GetFiles(_root, DataSeal.KeyFileName, SearchOption.AllDirectories).Single();
        await File.WriteAllBytesAsync(keyFile, RandomNumberGenerator.GetBytes(7), Ct);

        (_, string output) = await program.RunAsync(untilSeen: "will not open", input: null);

        Assert.Contains("will not open", output, StringComparison.Ordinal);
        AssertNamesNoPartOfThePlant(output);
    }

    // With the data key open, what the start reports before the studio's own
    // logging is set up hides the plant's names behind their aliases too.
    // Tried with a file in clear named after a station DataRelay already
    // knows, put in the stations' folder: the start reports it left out,
    // naming the file. Risk: the report of the stations left out, written at
    // every start, telling the plant's names to whoever reads the logs.
    [Fact]
    public async Task WithTheKey_TheStationsLeftOutAreReportedBehindAliases()
    {
        var program = new InstalledProgram(_root);
        await InstallThePlantAsync(program);
        await File.WriteAllTextAsync(Path.Combine(program.Stations, $"{Station}.json"), "{}", Ct);

        (_, string output) = await program.RunAsync(untilSeen: "left out", input: null, "--no-web");

        Assert.Contains("left out", output, StringComparison.Ordinal);
        Assert.Contains("alias-", output, StringComparison.Ordinal);
        AssertNamesNoPartOfThePlant(output);
    }

    private static void AssertNamesNoPartOfThePlant(string output)
    {
        foreach (string name in new[] { Station, PlcHost, Transaction, Procedure, SqlServer, Database })
        {
            Assert.DoesNotContain(name, output, StringComparison.OrdinalIgnoreCase);
        }
    }

    // A station imported and its credential set into the program running
    // under a working key, then the program stopped.
    private async Task InstallThePlantAsync(InstalledProgram program)
    {
        string incoming = Path.Combine(_root, "incoming");
        Directory.CreateDirectory(incoming);
        string demo = await File.ReadAllTextAsync(Path.Combine(Repository(), "samples", "demo", "linea1.json"), Ct);
        string station = demo
            .Replace("Linea1", Station, StringComparison.Ordinal)
            .Replace("localhost:4840", $"{PlcHost}:4840", StringComparison.Ordinal)
            .Replace("Workability", Transaction, StringComparison.Ordinal)
            .Replace("StorePiece", Procedure, StringComparison.Ordinal);
        // A sample renamed would leave the names out of the station, and the
        // test would then prove nothing.
        Assert.All(new[] { Station, PlcHost, Transaction, Procedure, "\"DemoDb\"" }, name => Assert.Contains(name, station, StringComparison.Ordinal));
        await File.WriteAllTextAsync(Path.Combine(incoming, "station.json"), station, Ct);

        await using (await program.StartAsync("Application started", "--no-web"))
        {
            string password = $"{Password}\n{Password}";
            (int made, string madeOutput) = await program.RunAsync(untilSeen: null, password, "setup", "--account", Account);
            Assert.True(made == 0, madeOutput);
            (int imported, string importOutput) = await program.RunAsync(untilSeen: null, Password, "stations", "import", incoming, "--account", Account);
            Assert.True(imported == 0, importOutput);
            (int kept, string keptOutput) = await program.RunAsync(
                untilSeen: null,
                $"{Password}\nServer={SqlServer},1;Database={Database};Integrated Security=true;TrustServerCertificate=true;Connect Timeout=2;Pooling=false",
                "credentials",
                "set",
                "DemoDb",
                "--account",
                Account);
            Assert.True(kept == 0, keptOutput);
        }
    }

    private static string Repository()
    {
        DirectoryInfo? folder = new(AppContext.BaseDirectory);
        while (folder is not null && !Directory.Exists(Path.Combine(folder.FullName, "samples", "demo")))
        {
            folder = folder.Parent;
        }

        return folder?.FullName ?? throw new DirectoryNotFoundException("The repository's samples were not found above the tests.");
    }
}
