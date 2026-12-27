using System.Security.Cryptography;
using System.Text;

namespace DataRelay.Engine.Secrets;

// The data key and the encryption every kept file shares. Whatever is sealed
// is tied to a purpose, so a file can neither be changed nor made to read as
// another one.
//
// Without a keeper nothing can be held safely, so this seals nothing and opens
// nothing, and nothing falls back on a plain file.
public sealed class DataSeal
{
    public const string Extension = ".sealed";

    internal const string PlacesFile = "where-from.txt";

    public const int KeySize = DataKey.SizeInBytes;

    private const string NoKeeper = "Nothing on this system can keep the data key.";
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int PasswordSize = 32;

    private readonly IDataKeyKeeper? _keeper;
    private readonly DataKey? _key;
    private readonly string[] _folders;

    public const string KeyFileName = "data.key";

    // The key's file goes in keyFolder. keptIn names every other folder of sealed files: with the key gone, what
    // they hold is what a new key would lose.
    public DataSeal(string keyFolder, IDataKeyKeeper? keeper, params string[] keptIn)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyFolder);

        _keeper = keeper;
        _folders = [keyFolder, .. keptIn];
        _key = keeper is null ? null : new DataKey(Path.Combine(keyFolder, KeyFileName), keeper, SomethingIsKept);
    }

    // Nothing plays DPAPI's part on other systems without a service manager
    // handing a key over.
    public static IDataKeyKeeper? KeeperOnThisSystem()
    {
        if (OperatingSystem.IsWindows())
        {
            return new DpapiKeyKeeper();
        }

        string? handedOver = Environment.GetEnvironmentVariable(HandedOverKeyKeeper.DirectoryVariable);
        return string.IsNullOrWhiteSpace(handedOver) ? null : new HandedOverKeyKeeper(handedOver);
    }

    public bool Available => _key is not null;

    public DataKeyState KeyState => _key?.State ?? DataKeyState.Absent;

    public bool CanSeal => Available && KeyState.Opens;

    // Where the key is kept, for whoever has to give access to it.
    public string? KeyFile => _keeper is null ? null : Path.Combine(_folders[0], KeyFileName);

    // Why what protects the key can be reached neither to open it nor to keep
    // a new one, null when it can: then nothing is set aside, put back or
    // made, and the fault is put right where DataRelay is installed.
    public string? KeeperUnreachable => _keeper?.Unreachable;

    // The key's bytes for a key copy, made now if there was none yet, so a
    // key copy exists wherever DataRelay runs. The caller zeroes them.
    public byte[] KeyForCopy() => Key.OpenOrCreate();

    // Names the key in use without revealing it, as IdOf does, so a key copy
    // can be told to hold it or not. Null while no key opens.
    public string? KeyId => WithOpenKey(IdOf);

    // A hash of a random 256-bit key, which cannot be turned back into it.
    // Hashed in two parts, so no copy of the key is left behind in memory.
    public static string IdOf(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData("DataRelay data key "u8);
        hash.AppendData(key);
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    // Every file kept under a key that will not open, then the key, moved into
    // destination: one folder for each place they came from, and a list naming
    // those places, so they can be put back by hand if the key ever opens again.
    // first, when given, moves elsewhere what the caller keeps under the key
    // and must not go with the rest; it runs only once the key is known not to
    // open, and before anything is moved.
    public void SetAside(string destination, Action? first = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        Key.SetAside(Path.Combine(destination, PlaceOf(0)), MovingKept(destination, first));
    }

    // The key of a key copy in place of one that will not open, which is moved
    // into destination, or is locked, which is written over when the copy's
    // key opens every file in kept, moved otherwise; the keeper protects it as
    // it protects a key it makes. False when it opens no file in any of kept.
    // Throws InvalidOperationException when the key opens again, or the keeper
    // is out of reach.
    public bool PutBack(byte[] key, string destination, IEnumerable<SealedFolder> kept)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        ArgumentNullException.ThrowIfNull(kept);
        SealedFolder[] folders = [.. kept];
        return Key.PutBack(key, destination, () => folders.Any(folder => folder.OpensWith(key)), () => OpensAll(folders, key));
    }

    // Kinds of files may share one folder, each opening only its own: a file
    // is left out only when the key opens it as none of them.
    private static bool OpensAll(IEnumerable<SealedFolder> folders, byte[] key) =>
        folders.SelectMany(folder => folder.TriedWith(key))
            .GroupBy(tried => tried.File, tried => tried.Opens)
            .All(file => file.Any(opens => opens));

    // The key of a key copy in place of the one in use, for an installation
    // that is to become the copy's: what is kept under the key in use, and
    // the key, are moved into destination as when setting aside, first
    // running before. False, with nothing moved, when that key is in use
    // already. Throws InvalidOperationException when the key in use will not
    // open.
    public bool Replace(byte[] key, string destination, Action? first = null)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        return Key.Replace(key, Path.Combine(destination, PlaceOf(0)), MovingKept(destination, first));
    }

    // The key in use kept anew under what keep makes of it, such as
    // passwords in place of the keeper's own protection: only the key's file
    // changes; after runs once it is written, before any other change.
    // Throws InvalidOperationException unless the key opens now.
    public void Rekeep(Func<byte[], byte[]> keep, Action? after = null)
    {
        ArgumentNullException.ThrowIfNull(keep);
        Key.Rekeep(keep, after);
    }

    // The password a private key DataRelay made for itself is kept under, so
    // a copy of the folder holding it does not carry a usable key. Drawn from
    // the data key, made now if there was none yet, so it needs no file of
    // its own and holds wherever the key does; null when no key opens.
    public Secret? PasswordFor(string use)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(use);
        return WithKeyOrNew(key => PasswordWith(key, use));
    }

    // A key of its own for one use, drawn from the data key as PasswordFor
    // draws a password; the caller keeps it for as long as it needs it.
    // Null when no key opens.
    public byte[]? KeyFor(string use)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(use);
        return WithKeyOrNew(key => KeyWith(key, use));
    }

    // As KeyFor, with the data key given: for a caller that holds it already,
    // such as one keeping it anew under its lock.
    public static byte[] KeyWith(byte[] key, string use)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(use);
        return HKDF.DeriveKey(HashAlgorithmName.SHA256, key, KeySize, info: Encoding.UTF8.GetBytes("DataRelay key " + use));
    }

    // The key made now if there was none yet; null when there is no keeper
    // or the key will not open.
    private T? WithKeyOrNew<T>(Func<byte[], T> derive) where T : class
    {
        if (_key is null)
        {
            return null;
        }

        byte[] key;
        try
        {
            key = _key.OpenOrCreate();
        }
        catch (InvalidOperationException)
        {
            return null;
        }

        try
        {
            return derive(key);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    // As PasswordFor, with a key given. HKDF ties each password to its use,
    // so one of them shown never gives away another, nor the key.
    public static Secret PasswordWith(byte[] key, string use)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(use);
        byte[] derived = HKDF.DeriveKey(HashAlgorithmName.SHA256, key, PasswordSize, info: Encoding.UTF8.GetBytes("DataRelay password " + use));
        try
        {
            return new Secret(Convert.ToBase64String(derived));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(derived);
        }
    }

    // A fresh random nonce per save: AES-GCM loses its protection if one ever
    // repeats under the same key. The tag makes any change to the file show.
    public byte[] Seal(byte[] value, string purpose)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentException.ThrowIfNullOrWhiteSpace(purpose);
        byte[] key = Key.OpenOrCreate();
        try
        {
            return SealWith(key, value, purpose);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    // With a key given, such as the one a keeper protects the data key under.
    internal static byte[] SealWith(byte[] key, byte[] value, string purpose)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(value);
        ArgumentException.ThrowIfNullOrWhiteSpace(purpose);

        byte[] content = new byte[NonceSize + TagSize + value.Length];
        Span<byte> nonce = content.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, value, content.AsSpan(NonceSize + TagSize), content.AsSpan(NonceSize, TagSize), Encoding.UTF8.GetBytes(purpose));
        return content;
    }

    // Null when it will not open, whatever the reason: no key, another key, or
    // a change to the content.
    public byte[]? Unseal(byte[] content, string purpose)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrWhiteSpace(purpose);
        return WithOpenKey(key => UnsealWith(key, content, purpose));
    }

    // Many contents under one purpose with the key read once, as a long file
    // of sealed lines needs: reading it for each would cost a keeper's round
    // trip per line. Null when no key opens; otherwise one value per content,
    // null for each that will not open.
    public byte[]?[]? UnsealEach(IReadOnlyList<byte[]> contents, string purpose)
    {
        ArgumentNullException.ThrowIfNull(contents);
        ArgumentException.ThrowIfNullOrWhiteSpace(purpose);
        return WithOpenKey(key => contents.Select(content => UnsealWith(key, content, purpose)).ToArray());
    }

    // With a key given, such as one from a key copy: to learn whether it is
    // the key the files on the disk were sealed with, or to open a file
    // sealed under it before it is in use.
    public static byte[]? UnsealWith(byte[] key, byte[] content, string purpose)
    {
        if (content.Length < NonceSize + TagSize)
        {
            return null;
        }

        try
        {
            byte[] value = new byte[content.Length - NonceSize - TagSize];
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(content.AsSpan(0, NonceSize), content.AsSpan(NonceSize + TagSize), content.AsSpan(NonceSize, TagSize), value, Encoding.UTF8.GetBytes(purpose));
            return value;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private DataKey Key => _key ?? throw new PlatformNotSupportedException(NoKeeper);

    // The key read for one use and zeroed after; null when none opens. Never
    // made: what only reads has nothing to lose without a key.
    private T? WithOpenKey<T>(Func<byte[], T?> use) where T : class
    {
        if (_key?.Open().Key is not { } key)
        {
            return null;
        }

        try
        {
            return use(key);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    // What moves before the key: first, then every file kept, into destination.
    private Action MovingKept(string destination, Action? first) => () =>
    {
        first?.Invoke();
        MoveKept(destination);
    };

    private void MoveKept(string destination)
    {
        Directory.CreateDirectory(destination);
        File.WriteAllLines(Path.Combine(destination, PlacesFile), _folders.Select((folder, index) => $"{PlaceOf(index)}: {Path.GetFullPath(folder)}"));
        for (int index = 0; index < _folders.Length; index++)
        {
            foreach (string file in KeptIn(_folders[index]))
            {
                string place = Path.Combine(destination, PlaceOf(index));
                Directory.CreateDirectory(place);
                File.Move(file, Path.Combine(place, Path.GetFileName(file)));
            }
        }
    }

    // Numbered, since two folders may share a name.
    private string PlaceOf(int index) =>
        $"{index + 1}-{Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(_folders[index])))}";

    private static List<string> KeptIn(string folder)
    {
        try
        {
            return [.. Directory.EnumerateFiles(folder, "*" + Extension)];
        }
        catch (DirectoryNotFoundException)
        {
            return [];
        }
    }

    // In doubt, something is: the answer decides whether a new key may be made.
    private bool SomethingIsKept() => _folders.Any(SomethingIsKeptIn);

    private static bool SomethingIsKeptIn(string folder)
    {
        try
        {
            return Directory.EnumerateFiles(folder, "*" + Extension).Any();
        }
        catch (DirectoryNotFoundException)
        {
            // Linux says the same of a file standing where the folder should be.
            return File.Exists(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }
}
