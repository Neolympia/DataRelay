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

    // What lets somebody change a file, or what a folder holds.
    [SupportedOSPlatform("windows")]
    public const FileSystemRights Writing = FileSystemRights.WriteData | FileSystemRights.AppendData
        | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles
        | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;

    // On Windows, who else can open the folder and the commands that close
    // it; null when nobody else can, or when Windows will not say.
    [SupportedOSPlatform("windows")]
    public static (string Who, string Commands)? OpenTo(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        using WindowsIdentity self = WindowsIdentity.GetCurrent();
        try
        {
            return Strangers(path, FileSystemRights.ReadData | Writing, self.User!);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }

    // On Windows, who can change the folder but the account DataRelay runs as,
    // the one asking, the administrators and the system, and the commands that
    // close it to them; null when nobody can. Throws when Windows will not say.
    [SupportedOSPlatform("windows")]
    public static (string Who, string Commands)? ChangeableBy(string path, SecurityIdentifier account)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(account);
        return Strangers(path, Writing, account);
    }

    [SupportedOSPlatform("windows")]
    private static (string Who, string Commands)? Strangers(string path, FileSystemRights reach, SecurityIdentifier account)
    {
        DirectorySecurity security = new DirectoryInfo(path).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
        IReadOnlyList<FileSystemAccessRule> rules = OwnAccess.RulesForStrangers(security, reach, account);
        string? owner = OwnAccess.StrangerOwning(security, account);
        if (rules.Count == 0 && owner is null)
        {
            return null;
        }

        string who = string.Join(", ", new[] { OwnAccess.Names(rules), owner is null ? "" : $"{owner}, who owns it" }.Where(each => each.Length > 0));
        return (who, CommandsToClose(path, rules, ownerToo: owner is not null, account));
    }

    // Accounts by their SID, whose names change with Windows' language. A
    // rule the folder does not inherit stays until it is taken away by name.
    [SupportedOSPlatform("windows")]
    private static string CommandsToClose(string path, IReadOnlyList<FileSystemAccessRule> rules, bool ownerToo, SecurityIdentifier account)
    {
        string[] own = [.. rules.Where(rule => !rule.IsInherited).Select(rule => $" \"*{rule.IdentityReference.Value}\"").Distinct()];
        string close = $"icacls \"{path}\" /inheritance:r /grant:r \"*{OwnAccess.Administrators.Value}:(OI)(CI)F\" \"*{OwnAccess.LocalSystem.Value}:(OI)(CI)F\" \"*{account.Value}:(OI)(CI)M\""
            + (own.Length == 0 ? "" : $" /remove:g{string.Concat(own)}");
        return ownerToo ? $"icacls \"{path}\" /setowner \"*{OwnAccess.Administrators.Value}\" && {close}" : close;
    }
}
