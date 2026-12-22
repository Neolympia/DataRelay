using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Hosting;

// Where each protocol keeps its files: a folder of its own under the root a
// host keeps them all in, named as its section is, so a second protocol never
// shares a file with the first.
public static class ProtocolFolders
{
    internal static string Of(IPlcProtocol protocol, string root)
    {
        ArgumentNullException.ThrowIfNull(protocol);
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        return Path.Combine(root, protocol.Name);
    }

    // Whether a file under the root, by its path there with '/' between
    // folders, belongs in a copy of the installation: the protocol whose
    // folder it is in says so (IPlcProtocol.IsKept); a file outside every
    // protocol's folder is nobody's.
    public static bool IsKept(PieceCatalog catalog, string path)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(path);
        int slash = path.IndexOf('/', StringComparison.Ordinal);
        return slash > 0
            && catalog.Protocols.FirstOrDefault(protocol => protocol.Name == path[..slash]) is { } owner
            && owner.IsKept(path[(slash + 1)..]);
    }
}
