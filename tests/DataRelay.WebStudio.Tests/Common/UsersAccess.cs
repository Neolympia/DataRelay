using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace DataRelay.WebStudio.Tests.Common;

// Opens a file, or a folder with what is in it, to every account of the
// computer, as a data drive usually is.
[SupportedOSPlatform("windows")]
internal static class UsersAccess
{
    public static void Give(string path)
    {
        var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        if (File.Exists(path))
        {
            var file = new FileInfo(path);
            FileSecurity its = file.GetAccessControl();
            its.AddAccessRule(new FileSystemAccessRule(users, FileSystemRights.Modify, AccessControlType.Allow));
            file.SetAccessControl(its);
            return;
        }

        var folder = new DirectoryInfo(path);
        DirectorySecurity security = folder.GetAccessControl();
        security.AddAccessRule(new FileSystemAccessRule(
            users,
            FileSystemRights.Modify,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Allow));
        folder.SetAccessControl(security);
    }
}
