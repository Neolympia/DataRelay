using System.Text.Json;

namespace DataRelay.Engine.Secrets;

// Credentials kept encrypted with the data key, one file each, holding the
// provider the credential was set for beside its connection. Only whoever
// can open that key can read them back, and a virtual service account cannot
// be logged into, so the value has to reach the running program, which
// encrypts it itself.
//
// Each file is read at every use, so a value saved here is what the next
// station to be applied gets, and nothing is kept in memory meanwhile. A
// station's credential comes only from here: nothing is read from the
// environment, where a password stays readable by whoever can list the
// service's variables.
public sealed class SealedSecrets(string folder, DataSeal seal) : ISecretResolver
{
    private readonly SealedFolder _files = SealedIn(folder, seal);

    // The start of every credential's file name. It keeps a name such as CON
    // from becoming a device name, and sets the credentials apart from the
    // other files of the folder.
    public const string FilePrefix = "credential-";

    public static SealedFolder SealedIn(string folder, DataSeal seal) => new(folder, "credential", seal);

    public bool Available => seal.Available;

    public DataKeyState KeyState => seal.KeyState;

    public const int MaxNameLength = 128;

    // A credential's name becomes a file's: anything else could leave the
    // folder or read differently on another file system, and a longer name
    // could not be a file's.
    public static bool IsValidName(string? name) =>
        name is { Length: > 0 and <= MaxNameLength } && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    public Credential? Resolve(string name) => Open(name).Value;

    public SealedState StateOf(string name) => Open(name).State;

    // Refuses an invalid name: it could otherwise reach another file.
    public void Save(string name, Credential value)
    {
        ArgumentNullException.ThrowIfNull(value);
        CheckName(name);
        _files.Write(FileNameOf(name), JsonSerializer.SerializeToUtf8Bytes(new Kept(value.Provider, value.Connection.Reveal())));
    }

    public void Remove(string name)
    {
        CheckName(name);
        _files.Delete(FileNameOf(name));
    }

    // The names of what is kept, in the upper case the files carry them in
    // and in the folder's order, which the shared prefix leaves as it is.
    // Another file in the folder is nobody's credential, and must not stop
    // the program from starting or the list from being read.
    public IReadOnlyList<string> Names()
    {
        if (!Available)
        {
            return [];
        }

        return [.. _files.Names().Select(NameIn).OfType<string>()];
    }

    // The credential a file of the folder keeps, by the file's name without
    // its extension; null for a file that keeps none.
    public static string? NameIn(string fileName)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        return fileName.StartsWith(FilePrefix, StringComparison.Ordinal) && IsValidName(fileName[FilePrefix.Length..])
            ? fileName[FilePrefix.Length..]
            : null;
    }

    // A name no credential can have is kept by no file: a draft may name one,
    // and must read as not set rather than reach another file. A file that
    // opens but does not say its provider is unreadable: which database it was
    // meant for would only be a guess, so it is set again.
    public (SealedState State, Credential? Value) Open(string name)
    {
        if (!Available || !IsValidName(name))
        {
            return (SealedState.Absent, null);
        }

        (SealedState state, byte[]? value) = _files.Open(FileNameOf(name));
        if (value is null)
        {
            return (state, null);
        }

        return CredentialIn(value) is { } credential ? (state, credential) : (SealedState.Unreadable, null);
    }

    // The credential a file keeps, out of its seal; null for one that does not
    // say its provider and its connection.
    public static Credential? CredentialIn(byte[] value)
    {
        try
        {
            return JsonSerializer.Deserialize<Kept>(value) is { } kept
                && !string.IsNullOrWhiteSpace(kept.Provider)
                && !string.IsNullOrEmpty(kept.Connection)
                ? new Credential(kept.Provider, new Secret(kept.Connection))
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // Upper-cased, so it is the same file whichever way a station spells the
    // credential.
    private static string FileNameOf(string name) => FilePrefix + name.ToUpperInvariant();

    // A class, not a record: a record prints its fields, and this holds a
    // password.
    private sealed class Kept(string? provider, string? connection)
    {
        public string? Provider { get; } = provider;

        public string? Connection { get; } = connection;
    }

    private static void CheckName(string name)
    {
        if (!IsValidName(name))
        {
            throw new ArgumentException("A credential's name holds only letters, digits and underscores.", nameof(name));
        }
    }
}
