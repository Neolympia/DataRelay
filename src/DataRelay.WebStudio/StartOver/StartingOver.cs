using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Audit;

namespace DataRelay.WebStudio.StartOver;

// Sets aside everything kept under a data key that will not open, and the key,
// so DataRelay starts again as a new installation, from its first account.
// The audit log is sealed under the key too, but is not set aside with the
// rest, which is deleted after a while: its months go into a folder beside
// them that nothing deletes, and the entry for starting over opens a new
// chain, under the new key this process makes.
// That entry follows the change, since before it no key opens the log; it is
// made by the service itself, as only a key made by the service's account
// opens for it.
public static class StartingOver
{
    public const string HandOverAgain = "The key handed over to protect the data key cannot be read: hand it over again where DataRelay is installed, then restart DataRelay; nothing is lost.";

    public const string OtherKey = "The copy's key opens nothing kept here: the copy is of another installation, or from before a start over.";

    public const string NotLost = "The key opens again, or nothing is kept under it: restart DataRelay.";

    // Each try, a second or more after the last, moves what is left into a
    // folder of its own, the key last.
    public const string NotMoved = "Not everything could be set aside. Trying again moves the rest to a folder of its own beside the first, the key last.";

    // Where it was all put, and, when the audit log could not record it, why.
    // Throws InvalidOperationException when the key opens again,
    // or was set aside meanwhile by another request or process.
    public static async Task<KeyReplaced> RunAsync(DataSeal seal, string dataDirectory, AuditLog audit, AuditActor actor, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(seal);
        ArgumentNullException.ThrowIfNull(audit);

        string place = new SetAsideFolder(dataDirectory, clock).NewPlace();
        string? log = await audit.PutAsideAsync(moveLog => seal.SetAside(place, moveLog));
        new StartOverCode(dataDirectory).RemoveIfItCan();

        // Everything is set aside by then: saying otherwise would send whoever
        // started over to try again over a folder already emptied.
        try
        {
            await audit.RecordAsync(new AuditRecord(AuditAction.StartedOver, actor, Detail: log is null ? place : $"{place}; {log}"), CancellationToken.None);
            return new KeyReplaced(place, null);
        }
        catch (AuditUnavailableException e)
        {
            return new KeyReplaced(place, e.Message);
        }
    }
}
