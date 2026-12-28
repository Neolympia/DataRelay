namespace DataRelay.WebStudio.Commands;

// Where a file really is: its path with every link among its folders
// followed. A command run by an administrator may be given a folder another
// account controls, who can put a link in its place while the command waits
// for a password or for DataRelay: what is deleted by the path given is then
// a file of theirs to choose.
internal static class PlainPath
{
    public static string Of(string path)
    {
        string full = Path.GetFullPath(path);
        return Path.GetDirectoryName(full) is { } folder ? Path.Combine(FolderOf(folder), Path.GetFileName(full)) : full;
    }

    // Only while it is where it was when Of gave the path: a folder that is a
    // link by now leads elsewhere.
    public static void Check(string plain)
    {
        if (Of(plain) != plain)
        {
            throw new IOException("Its folder has been replaced meanwhile.");
        }
    }

    public static void Delete(string plain)
    {
        Check(plain);
        File.Delete(plain);
    }

    private static string FolderOf(string folder)
    {
        if (Path.GetDirectoryName(folder) is not { } parent)
        {
            return folder;
        }

        string here = Path.Combine(FolderOf(parent), Path.GetFileName(folder));
        return Directory.ResolveLinkTarget(here, returnFinalTarget: true) is { } target ? FolderOf(target.FullName) : here;
    }
}
