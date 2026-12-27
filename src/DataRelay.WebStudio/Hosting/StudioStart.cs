using System.Security.Cryptography;
using DataRelay.Engine.Hosting;
using DataRelay.Engine.Logs;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.FirstStart;
using DataRelay.WebStudio.Snapshot;
using DataRelay.WebStudio.Unlock;

namespace DataRelay.WebStudio.Hosting;

// The start once the data key opens: a snapshot waiting to be restored put in
// place, the HTTPS certificate checked, the engine prepared, then the studio,
// on the local channel and, with the web, on its ports, until the process is
// asked to stop.
public static class StudioStart
{
    // web is null for --no-web, which leaves the channel alone; owner, set
    // under the Windows service, stops the studio when the service is stopped.
    public static async Task<Outcome> RunAsync(StartPlace place, LogAliases aliases, LocalChannel channel, Web? web, ServiceOwner? owner, ILoggerFactory logging)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(aliases);
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(logging);
        ILogger report = logging.CreateLogger("DataRelay");

        if (await RestoreAsync(place, report) is { } notRestored)
        {
            return new Outcome.Refused(notRestored);
        }

        // Checked before the engine starts, so a mistake made while installing
        // is seen at once rather than after the PLCs have been connected to.
        // Its own certificate opens under a password drawn from the data key,
        // once, as the engine's is: the key opened a moment ago, and a fault
        // that came since is refused like any other.
        if (place.Seal.PasswordFor(SelfSignedCertificate.KeyPasswordUse) is not { } httpsKeyPassword)
        {
            return new Outcome.Refused(StudioApp.KeyGone);
        }

        string? certificateError = null;
        using HttpsCertificate? certificate = web?.Network is null
            ? null
            : HttpsCertificate.Load(place.Data, httpsKeyPassword, TimeProvider.System, out certificateError);
        if (certificateError is not null)
        {
            return new Outcome.Refused(certificateError);
        }

        HttpsEndpoint? network = web?.Network is { } networkListening && certificate is not null ? new HttpsEndpoint(networkListening, certificate) : null;
        if (await PrepareAsync(place, aliases, logging) is not { } startup)
        {
            return new Outcome.Refused(StudioApp.KeyGone);
        }

        using AuditLog audit = new(AuditLog.DirectoryIn(place.Data), place.Seal, TimeProvider.System);
        UserStore opened;
        try
        {
            opened = await UserStore.OpenAsync(AccessSetup.FolderIn(place.Data, place.Seal), audit, CancellationToken.None);
        }
        catch (InvalidDataException exception)
        {
            return new Outcome.Refused(exception.Message);
        }

        using UserStore users = opened;
        var listening = new Listening(channel, web?.LocalUrl, network);
        WebApplication app = StudioApp.BuildWeb(startup, users, audit, place.Data, httpsKeyPassword, listening, place.Protocols, place.Keeper, place.Files, web?.Proxies, web?.KeyPagesOnNetwork == true);
        if (web is not null)
        {
            StartupReport.WriteNetwork(report, web.LocalUrl, network, TimeProvider.System);
        }

        StartupReport.WriteSetup(report, app.Services.GetRequiredService<SetupGate>(), web?.LocalUrl, channel);
        // Taken before running: the app disposes its services as it stops.
        StartAgain startAgain = app.Services.GetRequiredService<StartAgain>();
        using (owner?.Follow(app))
        {
            await app.RunAsync();
        }

        if (startAgain.Asked)
        {
            StartupReport.WriteStartingAgain(report);
            return new Outcome.Ended(ExitCode.StartAgain);
        }

        return new Outcome.Ended(ExitCode.Done);
    }

    // Before anything reads the data folder, the HTTPS certificate included.
    // One that cannot finish stops the start: stations of the snapshot with
    // credentials of before would run on a mix nobody ever configured. Null
    // when nothing stops the start.
    private static async Task<string?> RestoreAsync(StartPlace place, ILogger report)
    {
        var restorePlace = new SnapshotPlace(place.Data, place.Configuration, place.Protocols, place.Seal);
        var slots = new KeyPasswords(place.Seal, place.Keeper, place.Files.Slots, fromNetwork: false);
        try
        {
            RestoreOutcome restored = await SnapshotRestore.ApplyPendingAsync(restorePlace, () => new AuditLog(AuditLog.DirectoryIn(place.Data), place.Seal, TimeProvider.System), new RestoredSlots(slots.On, LeaveOnlyTo), TimeProvider.System, CancellationToken.None);
            StartupReport.WriteRestore(report, restored);
            return null;
        }
        catch (Exception exception) when (exception is AuditUnavailableException or IOException or UnauthorizedAccessException or CryptographicException or ArgumentException or InvalidDataException or SnapshotUnreadableException)
        {
            return $"The snapshot waiting in {SnapshotPlace.FolderIn(place.Data)} could not be put in place ({exception.Message}). Start again once the fault is put right; deleting {PendingRestore.Name}{DataSeal.Extension} there starts on what is on disk, which may be part of it.";
        }

        Action LeaveOnlyTo(IReadOnlyCollection<string> names)
        {
            KeyFileChange change = slots.KeepOnly(names);
            return () => slots.Undo(change);
        }
    }

    // Null when the data key stopped opening since the key's part of the start.
    private static async Task<EngineStartup?> PrepareAsync(StartPlace place, LogAliases aliases, ILoggerFactory logging)
    {
        try
        {
            EngineStartup startup = (await EnginePreparation.PrepareAsync(place.Configuration, logging, place.Protocols, place.Secrets, place.Seal, EngineSetup.Catalog, CancellationToken.None))
                .WithAliases(aliases);
            StartupReport.Write(logging.CreateLogger("DataRelay"), startup);
            return startup;
        }
        catch (DataKeyUnavailableException)
        {
            return null;
        }
    }

    // How the studio is reached: on this computer at LocalUrl, on the network
    // at Network when one is named, behind the proxies trusted; the key's
    // passwords turned on and off from the network too when KeyPagesOnNetwork.
    public sealed record Web(string LocalUrl, NetworkListening? Network, TrustedProxies Proxies, bool KeyPagesOnNetwork);

    // How the start ended once the key opened: an exit code, or a refusal
    // with its reason.
    public abstract record Outcome
    {
        private Outcome()
        {
        }

        public sealed record Ended(int ExitCode) : Outcome;

        public sealed record Refused(string Why) : Outcome;
    }
}
