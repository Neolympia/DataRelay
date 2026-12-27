using System.Globalization;
using DataRelay.Engine.Hosting;
using DataRelay.Engine.Logs;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Commands;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Hosting;
using DataRelay.WebStudio.StartOver;
using DataRelay.WebStudio.Unlock;
using Microsoft.Extensions.Hosting.Systemd;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Logging.EventLog;

// Every exit code is told in ExitCode.

// The command line's help and mistakes, and the terminal's commands, are in
// English, as DataRelay's logs and its messages to the PLC are, whatever the
// language of the system they run on.
CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
CommandLine.Reading reading = CommandLine.Read(args, ClientCommands.All(ChannelAddress.Of(CommandLine.DataDirectory()), Terminal.Console));
if (reading.Start is null && reading.Mistakes is null)
{
    return await CommandLine.InvokeAsync(reading, Console.Out, Console.Error);
}

// A service has no console. Under Windows the report and the reasons for not
// starting go to the event log, where the stations left out, the certificate's
// fingerprint and a mistake in the service's settings can be read. Under
// systemd they go to the journal, which takes each line's severity from a
// prefix: without it, `journalctl -p warning` would miss them all.
bool asWindowsService = OperatingSystem.IsWindows() && WindowsServiceHelpers.IsWindowsService();
bool asSystemdService = SystemdHelpers.IsSystemdService();
// Every log hides the plant's names once the data key opens (LogAliases);
// what is logged before, or under a key that will not open, stays in the clear.
var aliases = new LogAliases();
using ILoggerFactory bootstrapLogging = LoggerFactory.Create(logging =>
{
    if (asSystemdService)
    {
        logging.AddSystemdConsole();
    }
    else
    {
        logging.AddConsole();
    }

    logging.QuietPieces(EngineSetup.Catalog);
    // The platform check again, because the analyzer cannot see it in asWindowsService.
    if (asWindowsService && OperatingSystem.IsWindows())
    {
        logging.AddEventLog(new EventLogSettings { SourceName = StudioApp.EventLogSource });
    }

    logging.Services.HideLogsBehind(aliases);
});

ILogger report = bootstrapLogging.CreateLogger("DataRelay");
ProcessExit.Where where = asWindowsService
    ? new ProcessExit.Where.UnderWindowsService()
    : asSystemdService ? new ProcessExit.Where.UnderSystemd() : new ProcessExit.Where.AtConsole(Console.Error);
return await ProcessExit.RunAsync(report, where, async exit =>
{
    StartupReport.WriteVersion(report);
    if (reading.Start is not { } command)
    {
        return exit.Refuse(reading.Mistakes);
    }

    if (command.Problem is not null)
    {
        return exit.Refuse(command.Problem);
    }

    TrustedProxies? proxies = TrustedProxies.FromEnvironment(out string? proxyError);
    if (proxies is null)
    {
        return exit.Refuse(proxyError);
    }

    // Read with --no-web too, though nothing listens then: a variable that
    // cannot be understood is a mistake in the installation, said at the
    // start that has it rather than at the first start with the page.
    LocalListening? local = LocalListening.FromEnvironment(out string? portError);
    if (local is null)
    {
        return exit.Refuse(portError);
    }

    NetworkListening? listening = NetworkListening.FromEnvironment(local, out string? listenError);
    if (listenError is not null)
    {
        return exit.Refuse(listenError);
    }

    // Read only with the web: without it there is no page to put anywhere.
    string? keyPagesError = null;
    KeyPages? keyPages = command.Web ? KeyPages.FromEnvironment(local.Url, listening, out keyPagesError) : new KeyPages(local.Url, null);
    if (keyPages is null)
    {
        return exit.Refuse(keyPagesError);
    }

    string data = CommandLine.DataDirectory();
    RunningMark running;
    try
    {
        running = RunningMark.TakeForStudio(data);
    }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
    {
        return exit.Refuse(RunningMark.NotTaken(data, e));
    }

    using RunningMark runningMark = running;
    var channel = LocalChannel.Of(data);
    if (channel.WhyNotUsable() is { } noChannel)
    {
        return exit.Refuse(noChannel);
    }

    // A plant with nothing configured yet starts from an empty folder, which
    // is made rather than refused. Inside the data folder it is closed with it.
    PrivateFolder.Create(command.ConfigurationPath);
    StartupReport.WriteOpenFolders(report, command.ConfigurationPath.StartsWith(data + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
        ? [data]
        : [data, command.ConfigurationPath]);

    // The keeper that tells a key locked under the administrators' passwords
    // from one that will not open.
    SlotKeeper? keeper = SlotKeeper.Around(DataSeal.KeeperOnThisSystem());
    DataSeal seal = StudioSeal.Of(command.ConfigurationPath, CommandLine.SecretsDirectory(), data, keeper);
    if (seal.KeyFile is { } keyFile)
    {
        // Left by a crash while the key was kept anew, it may hold the key
        // without the passwords it is kept under.
        ReplacedFile.DropWhatACrashLeft(keyFile);
    }

    StartupReport.WriteDropped(report, new SetAsideFolder(data, TimeProvider.System).DropExpired());
    if (keeper is null)
    {
        return exit.Refuse(StudioApp.WhyNoStart(seal));
    }

    var place = new StartPlace(command.ConfigurationPath, data, CommandLine.ProtocolsDirectory(), CommandLine.SecretsDirectory(), seal, keeper, PasswordFiles.FullCost);
    StartupReport.WriteChannel(report, channel);
    switch (await KeyStart.RunAsync(place, aliases, channel, command.Web ? keyPages with { Proxies = proxies } : null, exit.Owner, report))
    {
        case KeyStart.Outcome.Refused refused:
            return exit.Refuse(refused.Why);
        case KeyStart.Outcome.Stopped:
            return ExitCode.Done;
    }

    StudioStart.Web? web = command.Web ? new StudioStart.Web(local.Url, listening, proxies, keyPages.OnNetwork) : null;
    return await StudioStart.RunAsync(place, aliases, channel, web, exit.Owner, bootstrapLogging) switch
    {
        StudioStart.Outcome.Refused refused => exit.Refuse(refused.Why),
        StudioStart.Outcome.Ended ended => ended.ExitCode,
        _ => throw new System.Diagnostics.UnreachableException()
    };
});
