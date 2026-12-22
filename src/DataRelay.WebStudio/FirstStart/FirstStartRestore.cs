using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.KeyCopy;
using DataRelay.WebStudio.Snapshot;
using DataRelay.WebStudio.StartOver;

namespace DataRelay.WebStudio.FirstStart;

// A fresh installation becoming the one a snapshot was taken of: the key of
// its key copy takes the place of the key made here, and the snapshot waits
// for the next start. Nothing here is worth keeping yet, but what is kept
// under the key made here is set aside, as when starting over, rather than
// deleted; the audit log's few lines go into a folder of their own.
public sealed class FirstStartRestore(DataSeal seal, InstallationSnapshot snapshot, KeyCopyFile copyFile, LastKeyCopy lastCopy, string dataDirectory, TimeProvider clock)
{
    // The key of the copy, which the caller zeroes. Throws
    // PasswordFileException when the copy will not open.
    public byte[] OpenCopy(byte[] file, Secret password) => copyFile.Read(file, password);

    // Throws SnapshotException when the snapshot is not under that key, or
    // will not open, or could not be put in place.
    public SnapshotContent ReadSnapshot(byte[] key, byte[] file, Secret? password) => snapshot.ReadUnder(key, file, password);

    // The copy's key in use, then the snapshot waiting under it. Throws
    // InvalidOperationException when the key in use will not open meanwhile.
    public async Task<Restored> RunAsync(byte[] key, SnapshotContent content, AuditLog audit, AuditActor actor)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(audit);

        // Nothing else seals at a first start but the log, which is held
        // while it moves, what the setup gate keeps out meanwhile, and the
        // count of wrong sign-ins: one saved between the move and the new
        // key will not open again, and the count then starts afresh, which
        // costs nothing on an installation with no account.
        string? place = null;
        string? log = null;
        if (seal.KeyId != DataSeal.IdOf(key))
        {
            string destination = new SetAsideFolder(dataDirectory, clock).NewPlace();
            bool replaced = false;
            log = await audit.PutAsideAsync(moveLog => replaced = seal.Replace(key, destination, moveLog));
            place = replaced ? destination : null;
        }

        string id = DataSeal.IdOf(key);
        SnapshotSummary summary = snapshot.Summarize(content);

        // After the change, as when the key is put back: the log is sealed
        // under the key, and the lines of before went with the key made here.
        await audit.RecordAsync(
            new AuditRecord(AuditAction.InstallationRestored, actor, Detail: $"{place ?? "nothing set aside"}; {log ?? "no log moved"}; {id}; {summary.Detail()}"),
            () =>
            {
                // Nobody is signed in: the next start's entry names where it
                // came from. It restores as an owner would, everything: there
                // is no account yet to keep, and the installation becomes the
                // one the snapshot was taken of.
                snapshot.PutAside(content, actor.Address is null ? "the first start" : $"the first start, from {actor.Address}", Role.Owner);
                // Counts as a copy made here: whoever restored holds that very file.
                lastCopy.Remember(clock.GetUtcNow(), id);
                return Task.CompletedTask;
            },
            CancellationToken.None);
        return new Restored(place, summary);
    }

    public sealed record Restored(string? SetAsideIn, SnapshotSummary Snapshot);
}
