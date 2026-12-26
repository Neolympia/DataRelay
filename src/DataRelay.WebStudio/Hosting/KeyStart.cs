using DataRelay.Engine.Logs;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.StartOver;

namespace DataRelay.WebStudio.Hosting;

// The start up to a data key that opens: a key locked under the
// administrators' passwords unlocked first (LockedStart), the logs put
// behind aliases, and under a key that will not open the page that puts it
// back or starts over, until a restart.
public static class KeyStart
{
    // The key's routes answer on the channel always; pages says where its pages
    // answer too, null without the web. owner, set under the Windows service,
    // stops them when the service is stopped, and so does stop.
    public static async Task<Outcome> RunAsync(StartPlace place, LogAliases aliases, LocalChannel channel, KeyPages? pages, ServiceOwner? owner, ILogger report, CancellationToken stop = default)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(aliases);
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(report);
        DataSeal seal = place.Seal;

        // The state is read once: a fault that came and went between two
        // readings would leave the code to start over beside a working key,
        // or serve the pages for a lost key over one that opens.
        DataKeyState keyState = seal.KeyState;

        // A key kept under the administrators' passwords waits here for one, on
        // the channel or the page;
        // the start then goes on as if the key had opened by itself.
        if (keyState == DataKeyState.Locked)
        {
            switch (await LockedStart.RunAsync(new LockedStart.Place(seal, place.Keeper, place.Files, place.Kept, place.Data), channel, pages, owner, report, stop))
            {
                case LockedStart.Outcome.Refused refused:
                    return new Outcome.Refused(refused.Why);
                case LockedStart.Outcome.Stopped:
                    return new Outcome.Stopped();
            }

            // A key that stops opening right after its unlock is a fault, not a
            // key lost: the page that starts over is for a key that never opened.
            keyState = seal.KeyState;
            if (keyState.WillNotOpen)
            {
                return new Outcome.Refused(StudioApp.KeyGone);
            }
        }

        SealedFolder aliasesDictionary = LogAliases.SealedIn(place.Data, seal);
        if (!keyState.WillNotOpen && aliases.Begin(seal, aliasesDictionary) && aliases.DictionaryWillNotOpen)
        {
            string? setAside = aliases.StartAnew(TimeProvider.System);
            if (setAside is not null || aliases.DictionaryWillNotOpen)
            {
                StartupReport.WriteAliasesDictionary(report, setAside, aliasesDictionary.PathOf(LogAliases.DictionaryName));
            }
        }

        // Under a key that will not open nothing can be read, accounts
        // included. The code that lets somebody start over is written anew,
        // and the studio offers only that, on the channel and, with the web,
        // on its page. While what protects the key is out of reach nothing can
        // be started over, so no code is written.
        var startOverCode = new StartOverCode(place.Data);
        try
        {
            if (keyState.WillNotOpen && seal.KeeperUnreachable is null)
            {
                startOverCode.WriteNew();
            }
            else
            {
                startOverCode.Remove();
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new Outcome.Refused($"The code to start over could not be written or removed at {startOverCode.Location} ({exception.Message}).");
        }

        StartupReport.WriteKey(report, keyState, seal, startOverCode);
        if (keyState.WillNotOpen)
        {
            string? certificateError = null;
            using HttpsCertificate? certificate = pages?.OpenCertificate(TimeProvider.System, out certificateError);
            if (certificateError is not null)
            {
                return new Outcome.Refused(certificateError);
            }

            HttpsEndpoint? network = pages?.On(certificate, report);

            using AuditLog audit = new(AuditLog.DirectoryIn(place.Data), seal, TimeProvider.System);
            await using WebApplication lostKey = StudioApp.BuildLostKey(seal, place.Kept, audit, place.Data, new Listening(channel, pages?.LocalUrl, network), place.Files.KeyCopy, pages?.Proxies);
            using (owner?.Follow(lostKey))
            {
                try
                {
                    await lostKey.RunAsync(stop);
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested)
                {
                    // Asked to stop while the routes were still starting.
                }
            }

            return new Outcome.Stopped();
        }

        return new Outcome.Opened();
    }

    // How the key's part of the start ended, one type per way, so a refusal
    // always has its reason and nothing else does.
    public abstract record Outcome
    {
        private Outcome()
        {
        }

        // The key opens: the start goes on.
        public sealed record Opened : Outcome;

        // The process was asked to stop before the key opened, or the page of a
        // key that will not open was stopped.
        public sealed record Stopped : Outcome;

        public sealed record Refused(string Why) : Outcome;
    }
}
