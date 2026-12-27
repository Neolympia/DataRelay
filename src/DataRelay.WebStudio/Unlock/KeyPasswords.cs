using System.Security.Cryptography;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Unlock;

// Whether the data key is kept under the administrators' passwords, and the
// changes to that while the key is open: turning it on with the first slot,
// off back to the system's protection, an administrator's slot given,
// written anew when their password changes, so the next start takes the new
// one, and taken away. fromNetwork is true when whoever installs let the
// pages of a locked key answer the network: then the passwords may be turned
// on and off from there too, since that is where they would be typed.
public sealed class KeyPasswords(DataSeal seal, SlotKeeper keeper, KeySlots slots, bool fromNetwork)
{
    public bool On => KeyFile.Read(seal) is { } file && KeySlots.Carries(file);

    // The names among names that hold a slot; null when the passwords are
    // off. Throws IOException when the key's file cannot be read, which says
    // nothing either way.
    public IReadOnlySet<string>? HoldersAmong(IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (Slots() is not { } file)
        {
            return null;
        }

        byte[] namesKey = NamesKey();
        try
        {
            return names.Where(name => KeySlots.Has(file, namesKey, name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(namesKey);
        }
    }

    // Whether the slots are already those Give would leave: name's own, open
    // to password, and none of a name outside holders. True with the passwords
    // off, when nobody holds one. Throws IOException when the key's file
    // cannot be read.
    public bool Fits(string name, Secret password, IReadOnlyCollection<string> holders)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(password);
        ArgumentNullException.ThrowIfNull(holders);

        return Slots() is not { } file
            || (HoldersAmong(holders)?.Count == KeySlots.Count(file) && slots.Opens(file, NamesKey, name, password));
    }

    // name's slot written under password, when the passwords are on, with every
    // slot of a name outside holders taken away. Throws IOException or
    // UnauthorizedAccessException when the key's file cannot be read or
    // written, which leaves it as it was.
    public void Give(string name, Secret password, IReadOnlyCollection<string> holders)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(password);
        ArgumentNullException.ThrowIfNull(holders);

        Change((file, key) => KeySlots.Carries(file)
            ? WithNamesKey(key, namesKey => KeySlots.Only(slots.Put(file, key, name, password), namesKey, [.. holders, name]))
            : file);
    }

    private byte[] NamesKey() => seal.KeyFor(KeySlots.NamesUse) ?? throw new IOException("The data key does not open.");

    // True when the file holds one slot alone. Throws IOException when the
    // key's file cannot be read.
    public bool OneSlotLeft() => Slots() is { } slots && KeySlots.Count(slots) == 1;

    // Null when the passwords are off. Throws IOException when the key's file,
    // or what protects it, cannot be read.
    private byte[]? Slots()
    {
        byte[] file = KeyFile.Read(seal) ?? throw new IOException("The data key's file could not be read.");
        try
        {
            return KeySlots.Carries(file) ? keeper.SlotsIn(file) : null;
        }
        catch (CryptographicException e)
        {
            throw new IOException("The data key's slots do not open here.", e);
        }
    }

    // name's slot taken away, when it has one. Throws LastSlotException for
    // the last slot, and IOException or UnauthorizedAccessException when the
    // key's file cannot be read or written, which leaves it as it was.
    public KeyFileChange TakeAway(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return Change((file, key) => WithNamesKey(key, namesKey => KeySlots.Without(file, namesKey, name)));
    }

    // The slots of names alone, when the passwords are on and one of them has
    // one: a restore put in place changes many accounts at once. Throws as
    // TakeAway when the key's file cannot be read or written.
    public KeyFileChange KeepOnly(IReadOnlyCollection<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);

        return Change((file, key) => KeySlots.Carries(file) ? WithNamesKey(key, namesKey => KeySlots.Only(file, namesKey, names)) : file);
    }

    // The file put back as it was before change, while it is still the one
    // change wrote. Throws as TakeAway when the file cannot be read or
    // written.
    public void Undo(KeyFileChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        if (change.Before.AsSpan().SequenceEqual(change.After))
        {
            return;
        }

        ChangeFile((file, _) => file.AsSpan().SequenceEqual(change.After) ? change.Before : file);
    }

    // keep is given the slots out of the system's protection, or the file as
    // it is when it carries none, and gives back that very array to change
    // nothing.
    private KeyFileChange Change(Func<byte[], byte[], byte[]> keep) => ChangeFile((file, key) =>
    {
        byte[] slots = KeySlots.Carries(file) ? keeper.SlotsIn(file) : file;
        byte[] kept = keep(slots, key);
        return ReferenceEquals(kept, slots) ? file : keeper.FileOf(kept);
    });

    private KeyFileChange ChangeFile(Func<byte[], byte[], byte[]> keep)
    {
        byte[]? before = null;
        byte[]? after = null;
        seal.Rekeep(key =>
        {
            before = KeyFile.Read(seal) ?? throw new IOException("The data key's file could not be read.");
            after = keep(before, key);
            return after;
        });
        return new KeyFileChange(before!, after!);
    }

    // Throws InvalidOperationException unless the key opens now and is not
    // under passwords already: a first slot in place of the file would drop
    // every other administrator's.
    public void TurnOn(string name, Secret password)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(password);

        seal.Rekeep(key =>
        {
            if (On)
            {
                throw new InvalidOperationException("The data key is under passwords already.");
            }

            byte[] file = keeper.FileOf(slots.Put(null, key, name, password));
            keeper.Hold(key);
            return file;
        });
    }

    // The keeper forgets the key it held once the file no longer needs it,
    // under the key's lock: a turning on that came between would otherwise
    // have its key forgotten, and lock the running process.
    public void TurnOff() => seal.Rekeep(keeper.System.Protect, keeper.Forget);

    // name's slot written anew under password, when the passwords are on and
    // name has one; the file as it was otherwise. Null when the key could
    // not be kept anew, its file out of reach or the key not open, which
    // leaves the file as it was: a file that cannot be read says nothing
    // about whether it holds slots.
    public KeyFileChange? TryPasswordChanged(string name, Secret password)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(password);
        if (KeyFile.Read(seal) is not { } current)
        {
            return null;
        }

        if (!KeySlots.Carries(current))
        {
            return new KeyFileChange(current, current);
        }

        try
        {
            return Change((file, key) => Has(file, key, name) ? slots.Put(file, key, name, password) : file);
        }
        catch (Exception e) when (IsKeyFault(e))
        {
            return null;
        }
    }

    // What keeping the key anew can meet: its file out of reach, a slot that
    // will not seal, or the key not open just then.
    internal static bool IsKeyFault(Exception e) =>
        e is IOException or UnauthorizedAccessException or CryptographicException or InvalidOperationException;

    private static bool Has(byte[] file, byte[] key, string name) => WithNamesKey(key, namesKey => KeySlots.Has(file, namesKey, name));

    private static T WithNamesKey<T>(byte[] key, Func<byte[], T> work)
    {
        byte[] namesKey = DataSeal.KeyWith(key, KeySlots.NamesUse);
        try
        {
            return work(namesKey);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(namesKey);
        }
    }

    // Null when the passwords may be turned on or off by this request: from
    // the computer DataRelay runs on, or from anywhere when the page that
    // unlocks answers the network too.
    public IResult? WhyNotHere(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return fromNetwork || ThisComputer.Asked(context)
            ? null
            : new Refusal("keyPasswords.thisComputerOnly", "The administrators' passwords are turned on or off on the computer DataRelay runs on.")
                .As(StatusCodes.Status403Forbidden);
    }

    // A passing fault: the file stays as it was, so nothing is lost.
    public static Reply NotChanged() =>
        Reply.No(
            new Refusal("keyPasswords.notChanged", "The data key's file could not be written, so nothing was changed; try again."),
            StatusCodes.Status503ServiceUnavailable);
}
