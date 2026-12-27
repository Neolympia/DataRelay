using System.Security.Cryptography;

namespace DataRelay.Engine.Secrets;

// The random key that encrypts what DataRelay keeps, stored protected by its
// keeper. It is read at every use, so nothing stays in memory and a fault that
// goes away, such as a folder out of reach, heals with no restart.
//
// A file that will not open is never replaced on its own: the fault may be
// temporary, and a new key would lose for good everything kept under this one.
internal sealed class DataKey(string file, IDataKeyKeeper keeper, Func<bool> somethingIsKept)
{
    public const int SizeInBytes = 32;

    private readonly Lock _changing = new();

    public DataKeyState State
    {
        get
        {
            (DataKeyState state, byte[]? key) = Open();
            if (key is not null)
            {
                CryptographicOperations.ZeroMemory(key);
            }

            return state;
        }
    }

    public (DataKeyState State, byte[]? Key) Open()
    {
        try
        {
            byte[] key = keeper.Unprotect(File.ReadAllBytes(file));
            return key.Length == SizeInBytes ? (DataKeyState.Usable, key) : (DataKeyState.Unreadable, null);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            // A drive that is not there, unplugged or a share out of reach,
            // says nothing about the key on it.
            if (!Directory.Exists(Path.GetPathRoot(Path.GetFullPath(file))))
            {
                return (DataKeyState.OutOfReach, null);
            }

            // While what protects the key is out of reach nothing can be told
            // about the key, nor a new one kept.
            if (keeper.Unreachable is not null)
            {
                return (DataKeyState.OutOfReach, null);
            }

            // Lost, if anything was kept under it: a new key made by the next
            // save would take its place with nobody having asked, and the real
            // one may yet come back.
            return (somethingIsKept() ? DataKeyState.Unreadable : DataKeyState.Absent, null);
        }
        catch (DataKeyLockedException)
        {
            return (DataKeyState.Locked, null);
        }
        catch (CryptographicException)
        {
            return (DataKeyState.Unreadable, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (DataKeyState.OutOfReach, null);
        }
    }

    public byte[] OpenOrCreate()
    {
        lock (_changing)
        {
            (DataKeyState state, byte[]? key) = Open();
            return state switch
            {
                DataKeyState.Usable => key!,
                DataKeyState.Absent => MakeFirst(),
                DataKeyState.Locked => throw new InvalidOperationException("The data key is kept under passwords and has not been unlocked; nothing can be saved until it is."),
                _ => throw new InvalidOperationException("The data key will not open; nothing can be saved until it opens again or DataRelay starts over.")
            };
        }
    }

    // The key in use kept anew, under what keep makes of it, in place of how
    // it was kept: only the key's own file changes, so everything sealed
    // under it opens as before. after runs once the file is written, still
    // under the lock, so no other change comes between. Throws
    // InvalidOperationException unless the key opens now.
    public void Rekeep(Func<byte[], byte[]> keep, Action? after = null)
    {
        lock (_changing)
        {
            (DataKeyState state, byte[]? key) = Open();
            if (state != DataKeyState.Usable)
            {
                throw new InvalidOperationException("Only a data key that opens can be kept anew.");
            }

            try
            {
                ReplacedFile.Write(file, keep(key!));
                after?.Invoke();
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key!);
            }
        }
    }

    // The key goes after everything kept under it, so a move cut short leaves
    // it unreadable and can be done again. Once both are gone the next save
    // makes a key with nothing kept.
    public void SetAside(string destination, Action moveWhatIsKept)
    {
        lock (_changing)
        {
            // With the keeper out of reach no new key could be kept either.
            if (!State.WillNotOpen || keeper.Unreachable is not null)
            {
                throw new InvalidOperationException("Only a data key that will not open, with its keeper within reach, can be set aside.");
            }

            moveWhatIsKept();
            MoveInto(destination);
        }
    }

    // A key from a key copy takes the place of one that will not open, or
    // that is locked under passwords nobody remembers, which goes into
    // destination rather than being overwritten. A locked one is written over
    // when the copy's key opens all that is kept: it is the same key then, and
    // left aside under the passwords of today it would still open what is kept
    // after they are changed or their accounts removed. False, with nothing changed,
    // when it opens nothing kept: a copy of another key, put in place, would
    // lose for good everything kept under this one. Checked under the lock,
    // so nothing is sealed meanwhile under another key.
    public bool PutBack(byte[] key, string destination, Func<bool> opensSomethingKept, Func<bool> opensAllThatIsKept)
    {
        lock (_changing)
        {
            DataKeyState state = State;
            if (!(state.WillNotOpen || state == DataKeyState.Locked) || keeper.Unreachable is not null)
            {
                throw new InvalidOperationException("Only a data key that will not open or is locked, with its keeper within reach, can be put back.");
            }

            if (key.Length != SizeInBytes || !opensSomethingKept())
            {
                return false;
            }

            if (state == DataKeyState.Locked && opensAllThatIsKept())
            {
                ReplacedFile.Write(file, keeper.Protect(key));
            }
            else
            {
                TakePlace(key, destination, moveWhatIsKept: null);
            }

            return true;
        }
    }

    // A key from a key copy takes the place of one that opens, or of none:
    // what is kept under the current key is moved first, the key after it, as
    // when setting aside. False, with nothing changed, when the key in place
    // is that very key already.
    public bool Replace(byte[] key, string destination, Action moveWhatIsKept)
    {
        lock (_changing)
        {
            if (key.Length != SizeInBytes)
            {
                throw new InvalidOperationException("A data key is replaced only by one of the same size.");
            }

            (DataKeyState state, byte[]? current) = Open();
            try
            {
                if (!state.Opens)
                {
                    throw new InvalidOperationException("The data key will not open; it is put back or set aside, not replaced.");
                }

                if (current is not null && CryptographicOperations.FixedTimeEquals(current, key))
                {
                    return false;
                }
            }
            finally
            {
                if (current is not null)
                {
                    CryptographicOperations.ZeroMemory(current);
                }
            }

            TakePlace(key, destination, moveWhatIsKept);
            return true;
        }
    }

    // The key protected before anything moves: a keeper that fails then
    // leaves the key in use where it was, rather than none at all. The old
    // key goes into destination, after what was kept under it when that moves.
    private void TakePlace(byte[] key, string destination, Action? moveWhatIsKept)
    {
        byte[] protectedKey = keeper.Protect(key);
        moveWhatIsKept?.Invoke();
        MoveInto(destination);
        ReplacedFile.Write(file, protectedKey);
    }

    private void MoveInto(string destination)
    {
        if (File.Exists(file))
        {
            Directory.CreateDirectory(destination);
            ReplacedFile.Move(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: false);
        }
    }

    // Another process can be making the first key too, the program and a command
    // from a terminal: one wins, and the other takes the winner's, since what it
    // sealed under its own would never open again.
    private byte[] MakeFirst()
    {
        byte[] key = RandomNumberGenerator.GetBytes(SizeInBytes);
        if (ReplacedFile.WriteNew(file, keeper.Protect(key)))
        {
            return key;
        }

        CryptographicOperations.ZeroMemory(key);
        return Open().Key ?? throw new InvalidOperationException("The data key will not open; nothing can be saved until it opens again or DataRelay starts over.");
    }
}
