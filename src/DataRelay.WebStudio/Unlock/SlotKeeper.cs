using System.Security.Cryptography;
using DataRelay.Engine.Secrets;

namespace DataRelay.WebStudio.Unlock;

// The system's keeper, or the administrators' passwords, whichever the key's
// file says it is kept under: the choice is the file itself, so turning the
// passwords on or off rewrites that file alone and needs no setting beside it.
//
// Under passwords the system's keeper still has its part: it protects the
// slots as it would the key, so a copy of the data folder taken elsewhere
// gives nobody a password to guess at. What follows the header in the key's
// file is what the system's keeper made of the slots.
//
// Under passwords the key is held in memory once somebody unlocks it, for as
// long as the process lives: it cannot be read from the disk again without a
// password, and asking for one at every use would stop the plant. That is
// the price of this way, and why it is a choice. Until then the key reads as
// locked, which nothing takes for lost.
//
// A key put in place by the program - the first, or one from a key copy - is
// protected by the system's keeper, so a key copy brings back a start that
// needs nobody.
//
// The key held is forgotten only when the passwords are turned off, never on
// a read: a read of the file as it was a moment before, racing a change, would
// otherwise drop the key just held and lock the running process.
public sealed class SlotKeeper(IDataKeyKeeper system) : IDataKeyKeeper
{
    private readonly Lock _holding = new();
    private byte[]? _held;

    public static SlotKeeper? Around(IDataKeyKeeper? system) => system is null ? null : new SlotKeeper(system);

    public IDataKeyKeeper System => system;

    public string? Unreachable => system.Unreachable;

    public byte[] Protect(byte[] key) => system.Protect(key);

    public byte[] Unprotect(byte[] protectedKey)
    {
        ArgumentNullException.ThrowIfNull(protectedKey);
        if (!KeySlots.Carries(protectedKey))
        {
            return system.Unprotect(protectedKey);
        }

        lock (_holding)
        {
            if (_held is not null)
            {
                return _held.ToArray();
            }
        }

        // Slots the system's keeper does not open here are no locked key: no
        // password would ever open one.
        SlotsIn(protectedKey);
        throw new DataKeyLockedException();
    }

    // The slots as KeySlots reads and writes them, out of the key's file and
    // back into it. Throws as the system's keeper does.
    public byte[] SlotsIn(byte[] file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return [.. KeySlots.HeaderOf(file), .. system.Unprotect(KeySlots.BodyOf(file))];
    }

    public byte[] FileOf(byte[] slots)
    {
        ArgumentNullException.ThrowIfNull(slots);
        return [.. KeySlots.HeaderOf(slots), .. system.Protect(KeySlots.BodyOf(slots))];
    }

    // The key a slot opened, kept from now on; the caller zeroes its own.
    public void Hold(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        lock (_holding)
        {
            Forget();
            _held = key.ToArray();
        }
    }

    public void Forget()
    {
        lock (_holding)
        {
            if (_held is not null)
            {
                CryptographicOperations.ZeroMemory(_held);
                _held = null;
            }
        }
    }
}
