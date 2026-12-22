using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.KeyCopy;

namespace DataRelay.WebStudio.StartOver;

// The data key that will not open, where starting over would put things, and
// what a key copy needs to put the key back: the sealed files its key has to
// open, how the copy is read, and where it is remembered as made.
public sealed class LostKey(
    DataSeal seal,
    string dataDirectory,
    TimeProvider clock,
    IReadOnlyList<SealedFolder> kept,
    KeyCopyFile copyFile,
    LastKeyCopy lastCopy) : IDisposable
{
    private readonly OneAtATime _turn = new();

    // The account that has to reach the key: on Windows, the one its
    // protection belongs to.
    public static string RunningAs => OperatingSystem.IsWindows() ? $@"{Environment.UserDomainName}\{Environment.UserName}" : Environment.UserName;

    public DataSeal Seal => seal;

    public string DataDirectory => dataDirectory;

    public TimeProvider Clock => clock;

    public KeyCopyFile CopyFile => copyFile;

    public StartOverCode Code => new(dataDirectory);

    public void Dispose() => _turn.Dispose();

    // Putting the key back or starting over, one at a time: reading a copy
    // costs seconds of key derivation, and starting over meanwhile would move
    // aside what the copy's key is about to open. Null when one is under way.
    public IDisposable? TryTakeTurn() => _turn.TryTake();

    // A key copy is put back over a key that will not open, and over one
    // locked under passwords nobody remembers; starting over only from the
    // first, since a locked key is not lost.
    public bool CanPutBack
    {
        get
        {
            DataKeyState state = seal.KeyState;
            return state.WillNotOpen || state == DataKeyState.Locked;
        }
    }

    // The key of a key copy in place of the one that will not open, or is
    // locked, which goes into a set-aside folder of its own, from the page
    // or from DataRelay key-copy restore. Returns that folder, or
    // null with nothing changed when the key opens nothing kept here. Throws
    // InvalidOperationException when the key opens again meanwhile, and
    // IOException or UnauthorizedAccessException when it cannot be put in
    // place.
    public async Task<KeyReplaced?> PutBackAsync(byte[] key, AuditLog audit, AuditActor actor)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(actor);

        string place = new SetAsideFolder(dataDirectory, clock).NewPlace();
        if (!seal.PutBack(key, place, kept))
        {
            return null;
        }

        Code.RemoveIfItCan();

        // Counts as a copy made here: whoever put it back holds that very file.
        lastCopy.Remember(clock.GetUtcNow(), DataSeal.IdOf(key));

        // After the change, unlike entries made while the key opens: the log
        // is sealed under the key, so before it went back in nothing could be
        // written. The key is in place by then, and saying otherwise would
        // send whoever put it back to do it again over a key that opens.
        try
        {
            await audit.RecordAsync(new AuditRecord(AuditAction.DataKeyRestored, actor, Detail: $"{place}; {DataSeal.IdOf(key)}"), CancellationToken.None);
            return new KeyReplaced(place, null);
        }
        catch (AuditUnavailableException e)
        {
            return new KeyReplaced(place, e.Message);
        }
    }

    public LostKeyView View()
    {
        DataKeyState state = seal.KeyState;
        return new(
            state.WillNotOpen,
            state == DataKeyState.OutOfReach,
            seal.KeeperUnreachable,
            seal.KeyFile ?? "",
            RunningAs,
            Code.Location,
            new SetAsideFolder(dataDirectory, clock).Location,
            (int)SetAsideFolder.KeptFor.TotalDays);
    }
}
