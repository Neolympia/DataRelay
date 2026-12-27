using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Unlock;

// The data key's file when it is kept under the administrators' passwords:
// one slot per administrator, each the key and the account's name under that
// account's password. A slot opens only for its own name, so one
// administrator's password never unlocks in another's name and the audit log
// can say who unlocked.
//
// Beside each slot, a tag of the name under a key drawn from the data key
// (NamesUse): with the key open, a slot is found by its name without its
// password, to be written anew or taken away; without the key, the tag names
// nobody.
//
// The header is plain text, so the file tells its kind before any password is
// asked, which is how the keeper knows it from the system's own protection.
// On the disk what follows it is under that protection too (SlotKeeper); here
// it is always as it was before.
public sealed class KeySlots
{
    public const string Header = "DataRelay key slots 2\n";

    public const string SlotHeader = "DataRelay key slot 1\n";

    // What the key the names are tagged under is drawn for (DataSeal.KeyFor).
    public const string NamesUse = "slot names";

    private static readonly byte[] HeaderBytes = Encoding.ASCII.GetBytes(Header);

    // A slot without its tag or its sealed content, or a null in the list,
    // makes the file damaged: the nullable annotations hold for the
    // properties, and the list's items are looked at after.
    private static readonly JsonSerializerOptions Whole = new()
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    private readonly PasswordFile _slot;

    public KeySlots(PasswordFile? slot = null)
    {
        _slot = slot ?? PasswordFile.Full(SlotHeader);
    }

    public static bool Carries(ReadOnlySpan<byte> file) => file.StartsWith(HeaderBytes);

    // The two parts of a file that carries slots.
    internal static byte[] HeaderOf(byte[] file) => file[..HeaderBytes.Length];

    internal static byte[] BodyOf(byte[] file) => file[HeaderBytes.Length..];

    // The file with the slot of name written anew under password, or added;
    // every other slot stays as it was. file is null for the first slot.
    // Throws IOException for a file that does not read as slots.
    public byte[] Put(byte[]? file, byte[] key, string name, Secret password)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(password);

        byte[] namesKey = DataSeal.KeyWith(key, NamesUse);
        byte[] content = Content(key, name);
        try
        {
            string tag = TagOf(namesKey, name);
            List<Slot> slots = [.. (file is null ? [] : SlotsToChange(file)).Where(slot => slot.Tag != tag)];
            slots.Add(new Slot(tag, Convert.ToBase64String(_slot.Write(content, password))));
            return FileOf(slots);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(content);
            CryptographicOperations.ZeroMemory(namesKey);
        }
    }

    // The file without the slot of name, or as it was when name has none.
    // Throws LastSlotException rather than take away the last slot, and
    // IOException for a file that does not read as slots.
    public static byte[] Without(byte[] file, byte[] namesKey, string name)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(namesKey);
        ArgumentNullException.ThrowIfNull(name);

        string tag = TagOf(namesKey, name);
        IReadOnlyList<Slot> slots = SlotsToChange(file);
        if (slots.All(slot => slot.Tag != tag))
        {
            return file;
        }

        if (slots.Count == 1)
        {
            throw new LastSlotException();
        }

        return FileOf([.. slots.Where(slot => slot.Tag != tag)]);
    }

    // The file with the slots of names alone, or as it was when none of them
    // has one, or it would change nothing: the last slots are never taken
    // away. Throws IOException for a file that does not read as slots.
    public static byte[] Only(byte[] file, byte[] namesKey, IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(namesKey);
        ArgumentNullException.ThrowIfNull(names);

        HashSet<string> tags = [.. names.Select(name => TagOf(namesKey, name))];
        IReadOnlyList<Slot> slots = SlotsToChange(file);
        Slot[] kept = [.. slots.Where(slot => tags.Contains(slot.Tag))];
        return kept.Length == 0 || kept.Length == slots.Count ? file : FileOf(kept);
    }

    // namesKey is the key drawn for NamesUse.
    public static bool Has(byte[] file, byte[] namesKey, string name)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(namesKey);
        ArgumentNullException.ThrowIfNull(name);

        string tag = TagOf(namesKey, name);
        return SlotsIn(file).Any(slot => slot.Tag == tag);
    }

    // Whether password opens the slot of name, that slot alone being tried.
    // namesKey gives the key drawn for NamesUse.
    public bool Opens(byte[] file, Func<byte[]> namesKey, string name, Secret password)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(namesKey);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(password);

        byte[] tagging = namesKey();
        try
        {
            string tag = TagOf(tagging, name);
            return Open(FileOf([.. SlotsIn(file).Where(slot => slot.Tag == tag)]), name, password) is { } opened && Forgotten(opened);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(tagging);
        }
    }

    private static bool Forgotten(Opened opened)
    {
        CryptographicOperations.ZeroMemory(opened.Key);
        return true;
    }

    public static int Count(byte[] file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return SlotsIn(file).Count;
    }

    // The key and the name as the slot spells it, or null for a wrong name
    // or password, which are not told apart. Every slot is tried whatever
    // the outcome, so the time taken does not tell which one opened.
    public Opened? Open(byte[] file, string name, Secret password)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(password);

        Opened? found = null;
        foreach (Slot slot in SlotsIn(file))
        {
            byte[] content;
            try
            {
                content = _slot.Read(Convert.FromBase64String(slot.Sealed), password);
            }
            catch (Exception e) when (e is PasswordFileException or FormatException)
            {
                continue;
            }

            try
            {
                string? owner = content.Length > DataSeal.KeySize ? Encoding.UTF8.GetString(content.AsSpan(DataSeal.KeySize)) : null;
                if (found is null && owner is not null && AccountName.AreTheSame(owner, name))
                {
                    found = new Opened(content[..DataSeal.KeySize], owner);
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(content);
            }
        }

        return found;
    }

    // Names compare without regard to case, as accounts do.
    private static string TagOf(byte[] namesKey, string name) =>
        Convert.ToHexString(HMACSHA256.HashData(namesKey, Encoding.UTF8.GetBytes(Folded(name.Trim()))));

    // In capitals, but for a character the accounts' comparison tells apart
    // from its capital (a long s from an S): two accounts must never share
    // one slot.
    private static string Folded(string name) =>
        string.Concat(name.EnumerateRunes().Select(rune =>
        {
            string written = rune.ToString();
            string capital = written.ToUpperInvariant();
            return written.Equals(capital, StringComparison.OrdinalIgnoreCase) ? capital : written;
        }));

    private static byte[] FileOf(IReadOnlyList<Slot> slots) => [.. HeaderBytes, .. JsonSerializer.SerializeToUtf8Bytes(new SlotsFile(slots))];

    private static byte[] Content(byte[] key, string name)
    {
        byte[] owner = Encoding.UTF8.GetBytes(name.Trim());
        byte[] content = new byte[key.Length + owner.Length];
        key.CopyTo(content, 0);
        owner.CopyTo(content, key.Length);
        return content;
    }

    // A file that is not one, or is damaged, holds no slot to open.
    private static IReadOnlyList<Slot> SlotsIn(byte[] file) => Read(file) ?? [];

    // A damaged file is never written over: written anew it would keep only
    // the slot being changed, and every other administrator's, which a
    // person could still mend from the file, would be gone.
    private static IReadOnlyList<Slot> SlotsToChange(byte[] file) =>
        Read(file) ?? throw new IOException("The data key's slots file is damaged; it is left as it is.");

    private static IReadOnlyList<Slot>? Read(byte[] file)
    {
        if (!Carries(file))
        {
            return null;
        }

        try
        {
            IReadOnlyList<Slot>? slots = JsonSerializer.Deserialize<SlotsFile>(file.AsSpan(HeaderBytes.Length), Whole)?.Slots;
            return slots?.Any(slot => slot is null) == true ? null : slots;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // A class, not a record: a record prints its fields, and this holds the key.
    public sealed class Opened(byte[] key, string name)
    {
        public byte[] Key { get; } = key;

        public string Name { get; } = name;
    }

    private sealed record Slot(string Tag, string Sealed);

    private sealed record SlotsFile(IReadOnlyList<Slot> Slots);
}
