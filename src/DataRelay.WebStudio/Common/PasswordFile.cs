using System.Security.Cryptography;
using System.Text;
using DataRelay.Engine.Secrets;

namespace DataRelay.WebStudio.Common;

// A content under a password of its maker's that DataRelay never keeps, so it
// can be attacked offline: PBKDF2-SHA256 at the iterations OWASP recommends,
// then AES-256-GCM, whose tag shows any change. The cost is not read from the
// file, so a file cannot ask for more work than DataRelay's own; a new salt per
// file gives every file its own key, which is what keeps a nonce from ever
// repeating under one key. Each kind of file has a header of its own.
public sealed class PasswordFile
{
    public const int Iterations = 600_000;

    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int KeySize = 32;

    // Plain text, so whoever finds the file on a shelf can tell what it is;
    // it is covered by the tag, and names the one format this version reads.
    private readonly byte[] _header;

    private readonly int _iterations;

    private PasswordFile(string header, int iterations)
    {
        ArgumentException.ThrowIfNullOrEmpty(header);
        _header = Encoding.ASCII.GetBytes(header);
        _iterations = iterations;
    }

    // The only cost the product writes and reads.
    public static PasswordFile Full(string header) => new(header, Iterations);

    // For the tests only, banned in src/: a file at a lower cost is that much
    // faster to attack offline.
    public static PasswordFile AtCost(string header, int iterations) => new(header, iterations);

    // What a file weighs beyond its content, which follows the header, the
    // salt, the nonce and the tag.
    public int Overhead => TagAt + TagSize;

    private int SaltAt => _header.Length;

    private int NonceAt => SaltAt + SaltSize;

    private int TagAt => NonceAt + NonceSize;

    // Whether a file says it is of this kind, before any password is asked.
    public bool Carries(ReadOnlySpan<byte> file) => file.StartsWith(_header);

    public byte[] Write(byte[] content, Secret password)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(password);

        byte[] file = new byte[Overhead + content.Length];
        _header.CopyTo(file, 0);
        Span<byte> salt = file.AsSpan(SaltAt, SaltSize);
        Span<byte> nonce = file.AsSpan(NonceAt, NonceSize);
        RandomNumberGenerator.Fill(salt);
        RandomNumberGenerator.Fill(nonce);

        byte[] key = KeyFrom(password, salt);
        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Encrypt(nonce, content, file.AsSpan(Overhead), file.AsSpan(TagAt, TagSize), _header);
            return file;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    public byte[] Read(byte[] file, Secret password)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(password);

        if (file.Length < Overhead || !Carries(file))
        {
            throw new PasswordFileException(PasswordFileRefusal.Damaged);
        }

        byte[] key = KeyFrom(password, file.AsSpan(SaltAt, SaltSize));
        try
        {
            byte[] content = new byte[file.Length - Overhead];
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(file.AsSpan(NonceAt, NonceSize), file.AsSpan(Overhead), file.AsSpan(TagAt, TagSize), content, _header);
            return content;
        }
        catch (CryptographicException exception)
        {
            throw new PasswordFileException(PasswordFileRefusal.PasswordMismatch, exception);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    // The same password typed on another keyboard can reach DataRelay as
    // other code points for the same letters; NFC makes them one string
    // (NIST SP 800-63B-4, 3.1.1.2).
    private byte[] KeyFrom(Secret password, ReadOnlySpan<byte> salt) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password.Reveal().Normalize(NormalizationForm.FormC)), salt, _iterations, HashAlgorithmName.SHA256, KeySize);
}
