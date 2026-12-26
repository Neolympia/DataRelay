using System.CommandLine;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Hosting;

// DataRelay [--no-web] runs DataRelay; DataRelay <command> runs one of the
// terminal's commands, every one a client of the routes (Commands).
// DataRelay --help lists them, and DataRelay <command> --help says what each
// takes.
// The arguments are ours, not configuration keys, and are read here so the host
// builders never see them.
// The stations and data folders named by a variable are made whole here: the
// paths shown on the page and in the log then carry this system's separators
// however the variable was written (C:/data/ from a POSIX shell), and a
// relative one means one place for the whole run.
public sealed record CommandLine(string ConfigurationPath, bool Web)
{
    public const string ConfigurationVariable = "DATARELAY_CONFIG";

    public const string DataVariable = "DATARELAY_DATA";

    // A mistake made while installing, said at once rather than as a crash the
    // service manager would keep restarting. Every sealed file of the stations'
    // folder is a station, so in a folder where the studio keeps sealed files
    // of its own they would be taken for stations, and a snapshot restored
    // there would remove them; the HTTPS certificate's folder and the
    // protocols' tree are other parts of a snapshot.
    public string? Problem
    {
        get
        {
            if (File.Exists(ConfigurationPath))
            {
                return $"{ConfigurationVariable} names the file {ConfigurationPath}; it has to be a folder.";
            }

            StringComparison sameName = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            string protocols = ProtocolsDirectory();
            bool own = StudioSeal.OwnFolders(DataDirectory()).Append(Path.GetDirectoryName(SelfSignedCertificate.FileIn(DataDirectory()))!)
                .Any(folder => string.Equals(Path.TrimEndingDirectorySeparator(folder), ConfigurationPath, sameName))
                || string.Equals(protocols, ConfigurationPath, sameName)
                || ConfigurationPath.StartsWith(protocols + Path.DirectorySeparatorChar, sameName);
            return own
                ? $"{ConfigurationVariable} names {ConfigurationPath}, where DataRelay keeps files of its own; the stations need a folder of theirs."
                : null;
        }
    }

    // The whole command line, the terminal's commands included. Start is set
    // when DataRelay itself is to run, which the program does inside
    // ProcessExit; Mistakes, when the arguments are
    // wrong, which the program says there too, so a service's wrong
    // arguments reach its log; anything else, the help and the terminal's
    // commands, is run by InvokeAsync. A response file (@file) is no way to
    // give DataRelay arguments: nothing here needs one, and it would read a
    // file nobody named as one.
    public static Reading Read(IReadOnlyList<string> args, IEnumerable<Command> commands)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(commands);
        var noWeb = new Option<bool>("--no-web") { Description = "Run without a network port or the page: only the local channel answers, for the terminal's commands." };
        var root = new RootCommand("DataRelay runs transactions between PLCs and databases, and serves a studio to edit stations, watch them and read the audit trail. Without a command, DataRelay runs.")
        {
            noWeb
        };

        foreach (Command command in commands)
        {
            root.Subcommands.Add(command);
        }

        // Never run: the program runs DataRelay itself, once Start says so.
        // The root alone is a start: a terminal's command that forgot its
        // action must never be taken for one, which would run a second
        // DataRelay.
        root.SetAction(new Func<ParseResult, int>(_ => throw new InvalidOperationException("The start runs outside the parser.")));

        foreach (Command command in root.Subcommands)
        {
            command.Validators.Add(result =>
            {
                if (result.GetResult(noWeb) is not null)
                {
                    result.AddError("--no-web is how DataRelay runs, and goes alone.");
                }
            });
        }

        ParseResult parsed = root.Parse(args, new ParserConfiguration { ResponseFileTokenReplacer = null });
        if (parsed.Errors.Count > 0)
        {
            string mistakes = string.Join(Environment.NewLine, [.. parsed.Errors.Select(error => error.Message), "DataRelay --help lists the commands."]);
            return new Reading(parsed, null, mistakes);
        }

        return ReferenceEquals(parsed.CommandResult.Command, root) && ReferenceEquals(parsed.Action, root.Action)
            ? new Reading(parsed, new CommandLine(DefaultConfigurationPath(), Web: !parsed.GetValue(noWeb)), null)
            : new Reading(parsed, null, null);
    }

    // A command of the terminal or the help; mistakes are said with the
    // usage's exit code.
    public static async Task<int> InvokeAsync(Reading reading, TextWriter output, TextWriter error, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(reading);
        ArgumentNullException.ThrowIfNull(error);
        if (reading.Mistakes is { } mistakes)
        {
            await error.WriteLineAsync(mistakes, cancel);
            return ExitCode.Refused;
        }

        return await reading.Result.InvokeAsync(new InvocationConfiguration { Output = output, Error = error }, cancel);
    }

    // What the arguments asked for.
    public sealed record Reading(ParseResult Result, CommandLine? Start, string? Mistakes);

    // Where a plant's stations live when nobody says otherwise: inside the data
    // folder, wherever that is, so that a snapshot of an installation finds
    // them where it left them.
    public static string DefaultConfigurationPath()
    {
        string? configured = Environment.GetEnvironmentVariable(ConfigurationVariable);
        return string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(DataDirectory(), "stations")
            : Whole(configured);
    }

    // What belongs to this installation rather than to the plant's
    // configuration: accounts, keys, lockouts, the audit log and the HTTPS
    // certificate.
    public static string DataDirectory()
    {
        string? configured = Environment.GetEnvironmentVariable(DataVariable);
        return string.IsNullOrWhiteSpace(configured) ? DefaultDataRoot() : Whole(configured);
    }

    // A drive's root keeps its separator.
    private static string Whole(string folder) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

    public static string SecretsDirectory() => Path.Combine(DataDirectory(), "secrets");

    // A folder for each protocol, where it keeps its files, such as its own
    // certificates and the PLCs' it trusts. Always inside the data
    // folder, so that a copy of it carries the identity the PLCs already
    // trust, and named by no protocol, so that a second one needs nothing here.
    public static string ProtocolsDirectory() => Path.Combine(DataDirectory(), "protocols");

    // Asked for without checking that the folder is there: on Linux, where a
    // profile may not have it yet, the check would answer nothing, and the
    // data, and the channel to a DataRelay at work, would be looked for in
    // whatever folder the command is run from.
    private static string DefaultDataRoot() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "DataRelay");
}
