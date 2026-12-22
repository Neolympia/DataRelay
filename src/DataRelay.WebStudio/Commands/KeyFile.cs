using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Commands;

// A service account's API key, read from a file for a command that runs
// unattended: never from an argument, which any account on the machine reads
// in the list of processes, nor from the environment, which a process's
// children inherit. The file has to be private, as the key is a password: a
// key others could read is refused before it is sent, not after.
public static class KeyFile
{
    // A key is a few dozen characters; anything much longer is not a key file.
    private const int LongestFile = 4096;

    public static Secret Read(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string full = Path.GetFullPath(path);
        try
        {
            if (WhoElseReads(full) is { } others)
            {
                throw new CommandException(ExitCode.Refused, $"The key file {full} {others}: make it its own account's alone, readable by nobody else, and since others could read it, revoke the key and put a new one there.");
            }

            if (new FileInfo(full).Length > LongestFile)
            {
                throw new CommandException(ExitCode.Refused, $"The key file {full} holds more than a key.");
            }

            string key = File.ReadAllText(full, Encoding.UTF8).Trim();
            return key.Length == 0
                ? throw new CommandException(ExitCode.Refused, $"The key file {full} is empty.")
                : new Secret(key);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new CommandException(ExitCode.Refused, $"The key file {full} does not exist.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new CommandException(ExitCode.Refused, $"The key file {full} cannot be read: {exception.Message}");
        }
    }

    // Null when the file is private; otherwise what makes it not, said after
    // its path. On Unix, a file with no bit for its group or the others is
    // read by its owner and root alone. Its owner is not compared with the
    // command's account, which .NET has no way to read: a file root reads
    // in another account's folder stays that account's to read or replace,
    // so such a key is that account's to keep.
    public static string? WhoElseReads(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return WindowsReaders(path);
        }

        const UnixFileMode Others = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute
            | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
        return (File.GetUnixFileMode(path) & Others) == 0 ? null : "can be read by its group or every account";
    }

    // The file belongs to this account or the administrators, and no rule,
    // inherited ones included, lets another account read it or change who
    // may: a file in a shared folder lets every user in, and a file another
    // account owns, or may change the rules of, is read by it whenever it
    // likes.
    [SupportedOSPlatform("windows")]
    private static string? WindowsReaders(string path)
    {
        const FileSystemRights Reach = FileSystemRights.ReadData | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;
        FileSecurity security = new FileInfo(path).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
        using WindowsIdentity self = WindowsIdentity.GetCurrent();
        bool Ours(SecurityIdentifier sid) => sid == self.User
            || sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid)
            || sid.IsWellKnown(WellKnownSidType.LocalSystemSid);
        var owner = security.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
        if (owner is null || !Ours(owner))
        {
            return $"belongs to {(owner is null ? "nobody" : WindowsAccount.Name(owner))}";
        }

        string[] others = [.. security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .Where(rule => rule.AccessControlType == AccessControlType.Allow && (rule.FileSystemRights & Reach) != 0)
            .Select(rule => (SecurityIdentifier)rule.IdentityReference)
            .Where(sid => !Ours(sid))
            .Distinct()
            .Select(WindowsAccount.Name)];
        return others.Length == 0 ? null : $"can be read by {string.Join(", ", others)}";
    }
}
