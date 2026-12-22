namespace DataRelay.Engine.Secrets;

// What protects the data key on this computer. Everything else about the
// encryption is the same whichever system holds the key.
public interface IDataKeyKeeper
{
    // Why the keeper can neither protect a key nor open one now, null when it
    // can. A fault put right where DataRelay is installed, with nothing lost:
    // the key reads as out of reach, and nothing is made or set aside meanwhile.
    string? Unreachable => null;

    byte[] Protect(byte[] key);

    // Throws a CryptographicException when the protected key will not open
    // here, a DataKeyLockedException while it waits for a password.
    byte[] Unprotect(byte[] protectedKey);
}
