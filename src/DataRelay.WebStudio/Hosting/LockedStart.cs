using System.Diagnostics;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.StartOver;
using DataRelay.WebStudio.Unlock;

namespace DataRelay.WebStudio.Hosting;

// The start of a DataRelay whose data key waits for an administrator's
// password: the routes that ask for it on the local channel and, with the
// web, on the page, until one of them unlocks the key. The process never
// asks at its own console: started by hand it waits as it does under a
// service manager, where nobody could answer there, and a terminal unlocks
// it with DataRelay unlock, through the same route as everyone else. The
// start then goes on in the same process, since the key unlocked lives only
// in its memory; the routes stop first, so the studio can take the channel
// and the port.
public static class LockedStart
{
    // The whole wait, from the code written for a key copy to the unlock
    // recorded in the audit log. pages is null without the web; owner, set
    // under the Windows service, stops the routes when the service is stopped.
    public static async Task<Outcome> RunAsync(Place place, LocalChannel channel, KeyPages? pages, ServiceOwner? owner, ILogger report, CancellationToken stop = default)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(report);

        // Lets whoever forgot every password put the key back from a key copy.
        var code = new StartOverCode(place.DataDirectory);
        try
        {
            code.WriteNew();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new Outcome.Refused($"The code to put the key back from a key copy could not be written at {code.Location} ({exception.Message}).");
        }

        string? certificateError = null;
        using HttpsCertificate? certificate = pages?.OpenCertificate(TimeProvider.System, out certificateError);
        if (certificateError is not null)
        {
            return new Outcome.Refused(certificateError);
        }

        HttpsEndpoint? network = pages?.On(certificate, report);

        StartupReport.WriteLocked(report, channel, place.DataDirectory, pages?.LocalUrl, network, code);
        using var unlock = new KeyUnlock(place.Seal, place.Keeper, place.Files.Slots, TimeProvider.System);
        using AuditLog audit = new(AuditLog.DirectoryIn(place.DataDirectory), place.Seal, TimeProvider.System);
        WebApplication page = StudioApp.BuildLocked(unlock, place.Kept, audit, place.DataDirectory, new Listening(channel, pages?.LocalUrl, network), place.Files.KeyCopy, pages?.Proxies);

        Unlocked? unlocked;
        using (owner?.Follow(page))
        {
            unlocked = await WaitAsync(unlock, page, stop);
        }

        if (unlocked is null)
        {
            return new Outcome.Stopped();
        }

        // Recorded once the key opens, since the log is sealed under it; a key
        // copy put back is recorded by the page, or here when it may not have been.
        AuditRecord? record = unlocked switch
        {
            Unlocked.ByPassword password => new AuditRecord(
                AuditAction.DataKeyUnlocked,
                new AuditActor(password.Name, AuditActor.Password, null),
                Detail: $"{password.Way}; {password.FailedBefore} wrong {(password.FailedBefore == 1 ? "answer" : "answers")} before"),
            Unlocked.ByKeyCopyUnrecorded => new AuditRecord(AuditAction.DataKeyRestored, new AuditActor(null, AuditActor.StartOverCode, null), Detail: place.Seal.KeyId),
            Unlocked.ByKeyCopy => null,
            _ => throw new UnreachableException()
        };
        if (record is not null)
        {
            try
            {
                await audit.RecordAsync(record, CancellationToken.None);
            }
            catch (AuditUnavailableException exception)
            {
                StartupReport.WriteUnlockNotRecorded(report, exception.Message);
            }
        }

        return new Outcome.KeyUnlocked();
    }

    // Null when the process was asked to stop before anybody unlocked.
    private static async Task<Unlocked?> WaitAsync(KeyUnlock unlock, WebApplication page, CancellationToken stop)
    {
        var stopping = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            try
            {
                await page.StartAsync(stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return null;
            }

            page.Lifetime.ApplicationStopping.Register(() => stopping.TrySetResult());
            using CancellationTokenRegistration stopped = stop.Register(() => stopping.TrySetResult());
            await Task.WhenAny(unlock.Done, stopping.Task);
            return unlock.Done.IsCompleted ? await unlock.Done : null;
        }
        finally
        {
            await page.StopAsync(CancellationToken.None);
            await page.DisposeAsync();
        }
    }

    // What a locked start works on. Kept names every sealed file's place, from
    // StudioSeal.KeptIn.
    public sealed record Place(DataSeal Seal, SlotKeeper Keeper, PasswordFiles Files, IReadOnlyList<SealedFolder> Kept, string DataDirectory);

    // How a locked start ended, one type per way, so a refusal always has its
    // reason and nothing else does.
    public abstract record Outcome
    {
        private Outcome()
        {
        }

        public sealed record KeyUnlocked : Outcome;

        // The process was asked to stop before anybody unlocked.
        public sealed record Stopped : Outcome;

        public sealed record Refused(string Why) : Outcome;
    }
}
