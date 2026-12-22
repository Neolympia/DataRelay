using DataRelay.WebStudio.Commands;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Hosting;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

public sealed class CommandLineTest
{
    // With no arguments the program runs with the web interface on and the
    // default configuration folder. A service started without arguments would
    // otherwise run headless or on a folder nobody chose.
    [Fact]
    public void NoArguments_RunsWithTheWebInterfaceOnTheDefaultFolder()
    {
        CommandLine command = Start([])!;

        Assert.True(command.Web);
        Assert.Equal(CommandLine.DefaultConfigurationPath(), command.ConfigurationPath);
    }

    // Without DATARELAY_CONFIG the stations are the stations folder inside the
    // data folder, wherever DATARELAY_DATA puts it; with the variable set it
    // wins, and it never moves the data folder. Tried with neither variable,
    // either one alone, and both. Kept anywhere else by default, a snapshot of
    // an installation moved by DATARELAY_DATA would look for its stations in a
    // folder nobody chose, and accounts, keys and the audit log must not
    // follow the stations into a folder chosen for the plant.
    [Theory]
    [InlineData(null, null)]
    [InlineData("plant", null)]
    [InlineData(null, "installation")]
    [InlineData("plant", "installation")]
    public void TheStationsFolder_FollowsTheDataFolderUnlessNamed(string? stations, string? data)
    {
        string defaultData;
        string actualStations;
        string actualData;
        try
        {
            Environment.SetEnvironmentVariable(CommandLine.ConfigurationVariable, null);
            Environment.SetEnvironmentVariable(CommandLine.DataVariable, null);
            defaultData = CommandLine.DataDirectory();

            Environment.SetEnvironmentVariable(CommandLine.ConfigurationVariable, stations);
            Environment.SetEnvironmentVariable(CommandLine.DataVariable, data);
            actualStations = CommandLine.DefaultConfigurationPath();
            actualData = CommandLine.DataDirectory();
        }
        finally
        {
            Environment.SetEnvironmentVariable(CommandLine.ConfigurationVariable, null);
            Environment.SetEnvironmentVariable(CommandLine.DataVariable, null);
        }

        Assert.Equal(stations is null ? Path.Combine(actualData, "stations") : Path.GetFullPath(stations), actualStations);
        Assert.Equal(data is null ? defaultData : Path.GetFullPath(data), actualData);
    }

    // A folder named by DATARELAY_CONFIG or DATARELAY_DATA comes out whole,
    // with this system's separators: tried with a relative path written with
    // forward slashes, for both. A path as written would show C:/data\secrets
    // on the lost-key page, and a relative one would hang on the current
    // folder at every use.
    [Fact]
    public void FoldersFromTheVariables_AreWholePathsWithThisSystemsSeparators()
    {
        string expected = Path.Combine(Environment.CurrentDirectory, "relative", "with", "slashes");
        (string actualStations, string actualData) = FoldersFrom("relative/with/slashes");

        Assert.Equal(expected, actualStations);
        Assert.Equal(expected, actualData);
    }

    // The protocols' folder is always the protocols folder inside the data
    // folder, wherever DATARELAY_DATA puts it, and no variable moves it:
    // tried without DATARELAY_DATA and with it. Kept anywhere else, a copy of
    // the data folder would bring DataRelay back with an identity no PLC
    // trusts.
    [Theory]
    [InlineData(null)]
    [InlineData("installation")]
    public void TheProtocolsFolder_IsInsideTheDataFolder(string? data)
    {
        string actualData;
        string actualProtocols;
        try
        {
            Environment.SetEnvironmentVariable(CommandLine.DataVariable, data);
            actualData = CommandLine.DataDirectory();
            actualProtocols = CommandLine.ProtocolsDirectory();
        }
        finally
        {
            Environment.SetEnvironmentVariable(CommandLine.DataVariable, null);
        }

        Assert.Equal(Path.Combine(actualData, "protocols"), actualProtocols);
    }

    // On Windows an absolute folder written as a POSIX shell passes it comes
    // out with backslashes and no separator at the end: tried with C:/data/
    // for both variables, and with C:/, which keeps its root's backslash.
    // Otherwise the lost-key page shows C:/data\secrets\data.key. Linux has
    // one separator, so there is nothing to try there.
    [Theory]
    [InlineData("C:/data/", @"C:\data")]
    [InlineData("C:/", @"C:\")]
    public void AWindowsFolderWrittenWithForwardSlashes_ComesOutWithBackslashes(string written, string expected)
    {
        Assert.SkipWhen(!OperatingSystem.IsWindows(), "Only Windows has a second separator.");

        (string actualStations, string actualData) = FoldersFrom(written);

        Assert.Equal(expected, actualStations);
        Assert.Equal(expected, actualData);
    }

    // Arguments the program does not know (an unknown option, a folder alone,
    // more than one folder, --no-web with a folder) are refused as a whole
    // rather than guessed at. Stations live in the stations folder and reach it
    // through DataRelay stations import, so a folder given on its own is a
    // mistake, and a mistyped option must not start the service on something
    // unintended.
    [Theory]
    [InlineData("--nope")]
    [InlineData("plant")]
    [InlineData("--no-web", "plant")]
    [InlineData("plant", "--no-web")]
    [InlineData("one", "two")]
    public void AnythingElse_IsRefused(params string[] args)
    {
        Assert.Null(Start(args));
        Assert.NotNull(CommandLine.Read(args, []).Mistakes);
    }

    // The terminal's commands, the help and the version are run by the
    // parser and never taken for DataRelay's start, and a mistake in any of
    // them, --no-web before a command included, ends with the usage's exit
    // code after saying what was wrong. A command read as the start would
    // run a second DataRelay on the same data folder.
    [Fact]
    public async Task TheTerminalsCommands_AreNeverTheStart()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var terminal = new Terminal(TextReader.Null, output, error, _ => null);
        IReadOnlyList<RouteCommand> Commands() => ClientCommands.All(ChannelAddress.Of(Path.GetTempPath()), terminal);

        CommandLine.Reading mistaken = CommandLine.Read(["--no-web", "state"], Commands());
        int exit = await CommandLine.InvokeAsync(mistaken, output, error, TestContext.Current.CancellationToken);

        Assert.All([["state"], ["state", "--help"], ["--help"], ["--version"]], (string[] args) => Assert.Null(CommandLine.Read(args, Commands()).Start));
        Assert.Null(mistaken.Start);
        Assert.NotNull(mistaken.Mistakes);
        Assert.Equal(ExitCode.Refused, exit);
        Assert.Contains("--no-web", error.ToString(), StringComparison.Ordinal);
    }

    // start-over takes nothing, and key-copy restore exactly one file: with
    // anything more or less, or an option it does not know where its file
    // goes, the line is a mistake, run by nobody. A command that sets aside
    // the whole configuration, or puts a key back, must never be read out of
    // arguments meant for something else.
    [Fact]
    public void TheKeysCommands_TakeExactlyTheirArguments()
    {
        var terminal = new Terminal(TextReader.Null, TextWriter.Null, TextWriter.Null, _ => null);
        IReadOnlyList<RouteCommand> Commands() => ClientCommands.All(ChannelAddress.Of(Path.GetTempPath()), terminal);

        Assert.All([["start-over"], ["key-copy", "restore", "line3.drkey"]], (string[] args) => Assert.Null(CommandLine.Read(args, Commands()).Mistakes));
        Assert.All(
            [["start-over", "plant"], ["--no-web", "start-over"], ["key-copy", "restore"], ["key-copy", "restore", "line3.drkey", "more"], ["key-copy", "restore", "--no-web"]],
            (string[] args) => Assert.NotNull(CommandLine.Read(args, Commands()).Mistakes));
    }

    // A configuration path that names a file is a mistake said at the start, and a
    // folder or a path not there yet is none. Created over, or crashed on, it would
    // send a service round a restart loop with no reason given.
    [Fact]
    public void AConfigurationPathNamingAFile_IsAProblem()
    {
        string file = Path.GetTempFileName();
        try
        {
            Assert.Contains(file, new CommandLine(file, Web: true).Problem, StringComparison.Ordinal);
            Assert.Null(new CommandLine(Path.GetTempPath(), Web: true).Problem);
            Assert.Null(new CommandLine(file + "-missing", Web: true).Problem);
        }
        finally
        {
            File.Delete(file);
        }
    }

    // A stations folder that is one where the studio keeps sealed files of its
    // own is a mistake said at the start, and any other folder, the data
    // folder's own stations folder included, is none. Tried with the data
    // folder, its secrets, audit, audit copy, snapshot, session keys and
    // HTTPS folders, the protocols' folder and a folder inside it, and the data folder
    // written in capitals on Windows. Started
    // there, the studio would take the accounts or the credentials for
    // stations, and a snapshot restored there would remove them.
    [Fact]
    public void AStationsFolderWhereTheStudioKeepsItsOwnFiles_IsAProblem()
    {
        string data = Path.Combine(Path.GetTempPath(), "DataRelayCommandLine", Guid.NewGuid().ToString("N"));
        string?[] problems;
        string? inCapitals;
        string? ownStations;
        try
        {
            Environment.SetEnvironmentVariable(CommandLine.DataVariable, data);
            problems = [.. new[] { data, "secrets", "audit", "audit-copy", "snapshot", "keys", "https", "protocols", Path.Combine("protocols", "opcUa", "trusted") }.Select(folder => new CommandLine(Path.Combine(data, folder), Web: true).Problem)];
            inCapitals = new CommandLine(data.ToUpperInvariant(), Web: true).Problem;
            ownStations = new CommandLine(Path.Combine(data, "stations"), Web: true).Problem;
        }
        finally
        {
            Environment.SetEnvironmentVariable(CommandLine.DataVariable, null);
        }

        Assert.All(problems, problem => Assert.Contains(CommandLine.ConfigurationVariable, problem, StringComparison.Ordinal));
        Assert.Equal(OperatingSystem.IsWindows(), inCapitals is not null);
        Assert.Null(ownStations);
    }

    // An argument starting with @ is an argument like any other, never a
    // file of arguments read in its place: one naming a file that holds
    // --no-web is refused as unknown. Read, it would let a file nobody named
    // as one decide how DataRelay starts.
    [Fact]
    public void AnArgumentNamingAFile_IsNotReadAsArguments()
    {
        string arguments = Path.Combine(Directory.CreateTempSubdirectory("datarelay-arguments-").FullName, "arguments.txt");
        File.WriteAllText(arguments, "--no-web");
        try
        {
            CommandLine.Reading reading = CommandLine.Read(["@" + arguments], []);

            Assert.Null(reading.Start);
            Assert.NotNull(reading.Mistakes);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(arguments)!, recursive: true);
        }
    }

    // DataRelay's own start or a command on the data folder, as the program
    // reads it from these arguments; null for anything else.
    private static CommandLine? Start(string[] args) => CommandLine.Read(args, []).Start;

    // The stations' and the data folder as the program reads them with both
    // variables set to the same text, the variables cleared after.
    private static (string Stations, string Data) FoldersFrom(string written)
    {
        try
        {
            Environment.SetEnvironmentVariable(CommandLine.ConfigurationVariable, written);
            Environment.SetEnvironmentVariable(CommandLine.DataVariable, written);
            return (CommandLine.DefaultConfigurationPath(), CommandLine.DataDirectory());
        }
        finally
        {
            Environment.SetEnvironmentVariable(CommandLine.ConfigurationVariable, null);
            Environment.SetEnvironmentVariable(CommandLine.DataVariable, null);
        }
    }
}
