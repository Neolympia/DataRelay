using System.Text;
using System.Xml.Linq;
using DataRelay.Engine.Secrets;
using Microsoft.AspNetCore.DataProtection.Repositories;

namespace DataRelay.WebStudio.Access;

// The keys that sign the session cookie, each in a file sealed whole under
// the data key: a copy of the data folder cannot forge a session, and a
// restart does not sign everybody out. A key that will not open is passed
// over, so a new one is made and people sign in again.
public sealed class SessionKeyRing(SealedFolder folder) : IXmlRepository
{
    public static string DirectoryIn(string dataDirectory) => Path.Combine(dataDirectory, "keys");

    public static SealedFolder FolderIn(string dataDirectory, DataSeal seal) => new(DirectoryIn(dataDirectory), "session-key", seal);

    public IReadOnlyCollection<XElement> GetAllElements() =>
    [
        .. folder.Names()
            .Select(folder.Open)
            .Where(opened => opened.State == SealedState.Sealed)
            .Select(opened => XElement.Parse(Encoding.UTF8.GetString(opened.Value!)))
    ];

    // The name Data Protection gives is key-{id}, which a file can carry.
    public void StoreElement(XElement element, string friendlyName)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentException.ThrowIfNullOrWhiteSpace(friendlyName);
        Directory.CreateDirectory(Path.GetDirectoryName(folder.PathOf(friendlyName))!);
        folder.Write(friendlyName, Encoding.UTF8.GetBytes(element.ToString(SaveOptions.DisableFormatting)));
    }
}
