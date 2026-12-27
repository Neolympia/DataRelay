using System.Text;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Snapshot;

// A snapshot as a file: its content sealed with the data key, never holding
// the key, so the file opens only where that key does. A password, when its
// maker chooses one, wraps the sealed file in a second layer, so whoever
// holds both the file and the key still needs it.
public sealed class SnapshotFile(DataSeal seal, PasswordFile underPassword)
{
    // Plain text, so whoever finds the file on a shelf can tell what it is.
    private const string SealedHeader = "DataRelay snapshot 1\n";

    public const string PasswordHeader = "DataRelay snapshot under a password 1\n";

    private const string Purpose = "DataRelay snapshot";

    private static readonly byte[] Header = Encoding.ASCII.GetBytes(SealedHeader);

    // The only layer under a password the product writes and reads.
    public static PasswordFile Password { get; } = PasswordFile.Full(PasswordHeader);

    // Whether a file says it is a snapshot, under a password or not.
    public static bool IsOne(ReadOnlySpan<byte> file) => file.StartsWith(Header) || Password.Carries(file);

    public byte[] Write(SnapshotContent content, Secret? password)
    {
        ArgumentNullException.ThrowIfNull(content);
        byte[] file = [.. Header, .. seal.Seal(content.ToBytes(), Purpose)];
        return password is null ? file : underPassword.Write(file, password);
    }

    // A password given for a file that has none is not needed, and not asked
    // about: the page offers the field whatever the file.
    public SnapshotContent Read(byte[] file, Secret? password) =>
        Read(file, password, sealedContent => seal.Unseal(sealedContent, Purpose));

    // As Read, under a key given rather than the one in use: that of a key
    // copy, before it takes the place of the key in use.
    public SnapshotContent ReadUnder(byte[] key, byte[] file, Secret? password)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Read(file, password, sealedContent => DataSeal.UnsealWith(key, sealedContent, Purpose));
    }

    private SnapshotContent Read(byte[] file, Secret? password, Func<byte[], byte[]?> unseal)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (underPassword.Carries(file))
        {
            if (password is null)
            {
                throw new SnapshotException(SnapshotRefusal.PasswordNeeded);
            }

            try
            {
                file = underPassword.Read(file, password);
            }
            catch (PasswordFileException refused)
            {
                throw new SnapshotException(refused.Refusal == PasswordFileRefusal.Damaged ? SnapshotRefusal.Damaged : SnapshotRefusal.PasswordMismatch, refused);
            }
        }

        if (!file.AsSpan().StartsWith(Header))
        {
            throw new SnapshotException(SnapshotRefusal.Damaged);
        }

        byte[] sealedContent = file[Header.Length..];
        byte[] bytes = unseal(sealedContent) ?? throw new SnapshotException(SnapshotRefusal.OtherKey);
        return SnapshotContent.From(bytes) ?? throw new SnapshotException(SnapshotRefusal.Damaged);
    }
}
