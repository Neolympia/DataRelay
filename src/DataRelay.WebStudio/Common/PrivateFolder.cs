using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace DataRelay.WebStudio.Common;

// The folders DataRelay keeps its files in. Sealing hides what a file holds,
// not that it is there: whoever may write the folder can delete the accounts,
// put yesterday's station back or take the code to start over. On Windows a
// file inherits its folder's rules, and a folder made on a data drive those of
// the drive, which usually let every account of the computer change it.
public static class PrivateFolder
{
    // Made, where it does not exist, for the account DataRelay runs as, the
    // administrators and the system alone. One that exists keeps the rules
    // somebody gave it: closing it unasked could shut a backup out.
    public static void Create(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (OperatingSystem.IsWindows() && !Directory.Exists(path))
        {
            var security = new DirectorySecurity();
            OwnAccess.Close(security, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit);
            new DirectoryInfo(path).Create(security);
            return;
        }

        Directory.CreateDirectory(path);
    }

    // On Windows, who else can open the folder and the commands that close
    // it; null when nobody else can, or when Windows will not say.
    [SupportedOSPlatform("windows")]
    public static (string Who, string Commands)? OpenTo(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        const FileSystemRights Reach = FileSystemRights.ReadData | FileSystemRights.WriteData | FileSystemRights.AppendData
            | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles
            | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;
        DirectorySecurity security;
        try
        {
            security = new DirectoryInfo(path).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }

        IReadOnlyList<FileSystemAccessRule> rules = OwnAccess.RulesForStrangers(security, Reach);
        string? owner = OwnAccess.StrangerOwning(security);
        if (rules.Count == 0 && owner is null)
        {
            return null;
        }

        string who = string.Join(", ", new[] { OwnAccess.Names(rules), owner is null ? "" : $"{owner}, who owns it" }.Where(each => each.Length > 0));
        return (who, CommandsToClose(path, rules, ownerToo: owner is not null));
    }

    // Accounts by their SID, whose names change with Windows' language. A
    // rule the folder does not inherit stays until it is taken away by name.
    [SupportedOSPlatform("windows")]
    private static string CommandsToClose(string path, IReadOnlyList<FileSystemAccessRule> rules, bool ownerToo)
    {
        using WindowsIdentity self = WindowsIdentity.GetCurrent();
        string[] own = [.. rules.Where(rule => !rule.IsInherited).Select(rule => $" \"*{rule.IdentityReference.Value}\"").Distinct()];
        string close = $"icacls \"{path}\" /inheritance:r /grant:r \"*{OwnAccess.Administrators.Value}:(OI)(CI)F\" \"*{OwnAccess.LocalSystem.Value}:(OI)(CI)F\" \"*{self.User!.Value}:(OI)(CI)M\""
            + (own.Length == 0 ? "" : $" /remove:g{string.Concat(own)}");
        return ownerToo ? $"icacls \"{path}\" /setowner \"*{OwnAccess.Administrators.Value}\" && {close}" : close;
    }
}
