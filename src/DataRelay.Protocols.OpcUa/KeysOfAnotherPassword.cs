using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DataRelay.Engine.Secrets;

namespace DataRelay.Protocols.OpcUa;

// The engine's own keys are written under a password drawn from the data
// key. Under a new data key - after starting over, or in a PKI folder from
// before the password was drawn so - they no longer open, and the SDK
// refuses to start on a certificate whose key it cannot read rather than
// making another. A mark beside them names the password they were written
// under without revealing it: when it names another one, every key of the
// engine's own is moved aside, never deleted, and new ones are made. The mark is written after the move, so a
// start cut short in between moves what is left at the next one.
internal static class KeysOfAnotherPassword
{
    public const string MarkFile = "key-password.id";
    public const string Folder = "set-aside";

    // The SDK's directory store of the engine's own identity: private keys in
    // one folder, the certificates' public halves in the other.
    public static readonly IReadOnlyList<string> OwnFolders = ["private", "certs"];

    // Where they went; null when they are this password's, or there were none.
    public static string? SetAside(string pkiRoot, Secret password, DateTime utcNow)
    {
        string mark = Path.Combine(pkiRoot, MarkFile);
        string expected = MarkOf(password);
        if (File.Exists(mark) && File.ReadAllText(mark) == expected)
        {
            return null;
        }

        string[] kept = [.. OwnFolders.Where(folder => HoldsAnything(Path.Combine(pkiRoot, folder)))];
        string? destination = null;
        if (kept.Length > 0)
        {
            destination = Unused(Path.Combine(pkiRoot, Folder, utcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)));
            Directory.CreateDirectory(destination);
            foreach (string folder in kept)
            {
                Directory.Move(Path.Combine(pkiRoot, folder), Path.Combine(destination, folder));
            }
        }

        Directory.CreateDirectory(pkiRoot);
        ReplacedFile.Write(mark, Encoding.UTF8.GetBytes(expected));
        return destination;
    }

    // A clock that starts at the same time at every boot, as on a device
    // without a battery, would otherwise name an earlier place again.
    private static string Unused(string place)
    {
        string unused = place;
        for (int next = 2; Directory.Exists(unused); next++)
        {
            unused = string.Create(CultureInfo.InvariantCulture, $"{place}-{next}");
        }

        return unused;
    }

    // The password is drawn from a random 256-bit key, so its hash cannot be
    // turned back into it.
    private static string MarkOf(Secret password) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("DataRelay key password " + password.Reveal())));

    private static bool HoldsAnything(string folder) =>
        Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any();
}
