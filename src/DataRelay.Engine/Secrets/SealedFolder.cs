using System.Globalization;
using System.Security.Cryptography;

namespace DataRelay.Engine.Secrets;

// One folder of sealed files of one kind, each tied to its kind and its name:
// a file renamed or moved over another reads as damaged, never as the other.
// The name is tied in upper case, since not every file system tells case apart.
public sealed class SealedFolder(string folder, string kind, DataSeal seal)
{
    public IReadOnlyList<string> Names()
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        return
        [
            .. Directory.GetFiles(folder, "*" + DataSeal.Extension)
                .Select(file => Path.GetFileNameWithoutExtension(file)!)
                .Order(StringComparer.Ordinal)
        ];
    }

    public string PathOf(string name) => Path.Combine(folder, name + DataSeal.Extension);

    public bool Holds(string name) => File.Exists(PathOf(name));

    // State and value from one reading of the file, so a change in between
    // cannot give a state that does not match the value. Only a file truly not
    // there is absent: one out of reach is unreadable, since being absent could
    // let the caller go on as if it had never existed.
    public (SealedState State, byte[]? Value) Open(string name)
    {
        try
        {
            return OpenInReach(name);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (SealedState.Unreadable, null);
        }
    }

    // As Open, for whoever has to tell a file that does not open from one out
    // of reach, maybe for a moment: for that one it throws IOException or
    // UnauthorizedAccessException.
    public (SealedState State, byte[]? Value) OpenInReach(string name)
    {
        byte[] content;
        try
        {
            content = File.ReadAllBytes(PathOf(name));
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return (SealedState.Absent, null);
        }

        return seal.Unseal(content, PurposeOf(name)) is { } value ? (SealedState.Sealed, value) : (SealedState.Unreadable, null);
    }

    // Whether the key opens at least one file here: a key from a key
    // copy goes back in place only if it opens what is on the disk, since a
    // copy of another key would lose for good everything kept under this one.
    public bool OpensWith(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Names().Any(name => Opens(name, key));
    }

    // Every file here and whether the key opens it as one of this kind; one
    // that cannot be read does not open.
    internal IEnumerable<(string File, bool Opens)> TriedWith(byte[] key) =>
        Names().Select(name => (PathOf(name), Opens(name, key)));

    private bool Opens(string name, byte[] key)
    {
        byte[] content;
        try
        {
            content = File.ReadAllBytes(PathOf(name));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        if (DataSeal.UnsealWith(key, content, PurposeOf(name)) is not { } value)
        {
            return false;
        }

        CryptographicOperations.ZeroMemory(value);
        return true;
    }

    // What a file of this name here would hold, from bytes read elsewhere:
    // null when they are not such a file under this key.
    public byte[]? Unseal(string name, byte[] content) => seal.Unseal(content, PurposeOf(name));

    // As Unseal, under a key given rather than the one in use: that of a key
    // copy, before it is put in place.
    public byte[]? UnsealUnder(byte[] key, string name, byte[] content) => DataSeal.UnsealWith(key, content, PurposeOf(name));

    public void Write(string name, byte[] value) => ReplacedFile.Write(PathOf(name), seal.Seal(value, PurposeOf(name)));

    public bool Delete(string name)
    {
        string file = PathOf(name);
        if (!File.Exists(file))
        {
            return false;
        }

        File.Delete(file);
        return true;
    }

    private string PurposeOf(string name) =>
        string.Create(CultureInfo.InvariantCulture, $"DataRelay {kind} {name.ToUpperInvariant()}");
}
