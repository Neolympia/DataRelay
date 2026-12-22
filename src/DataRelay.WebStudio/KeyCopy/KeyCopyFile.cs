using System.Security.Cryptography;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.KeyCopy;

// The data key alone as a file, under a password of its keeper's: the half of
// a full restore a snapshot never holds. Whoever has only one of the two has
// nothing, so each can be kept by someone else.
public sealed class KeyCopyFile(PasswordFile underPassword)
{
    // Plain text, so whoever finds the file on a shelf can tell what it is.
    public const string Header = "DataRelay key copy 1\n";

    // At the full cost, the only one the product writes and reads.
    public static PasswordFile Password { get; } = PasswordFile.Full(Header);

    public byte[] Write(byte[] key, Secret password)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length != DataSeal.KeySize)
        {
            throw new ArgumentException("A data key is 32 bytes.", nameof(key));
        }

        return underPassword.Write(key, password);
    }

    // Only a file written under this password passes the tag; one whose
    // content is not 32 bytes is still refused as damaged. The caller zeroes
    // the key.
    public byte[] Read(byte[] file, Secret password)
    {
        byte[] key = underPassword.Read(file, password);
        if (key.Length == DataSeal.KeySize)
        {
            return key;
        }

        CryptographicOperations.ZeroMemory(key);
        throw new PasswordFileException(PasswordFileRefusal.Damaged);
    }
}
