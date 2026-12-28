using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace DataRelay.WebStudio.Common;

// Who may open what DataRelay keeps to itself on Windows: the account it runs
// as, the computer's administrators and the system. Anybody else named in a
// file's or a folder's access list is a stranger to it. The account is this
// process's unless another is said, as by a command, which runs as a person.
[SupportedOSPlatform("windows")]
public static class OwnAccess
{
    public static readonly SecurityIdentifier Administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    public static readonly SecurityIdentifier LocalSystem = new(WellKnownSidType.LocalSystemSid, null);

    // Rules for these name whoever owns the thing, who is judged apart.
    private static readonly SecurityIdentifier[] ItsOwner = [new(WellKnownSidType.CreatorOwnerSid, null), new("S-1-3-4")];

    // Its own rules alone, nothing inherited from a folder that may be shared.
    public static void Close(FileSystemSecurity security, InheritanceFlags within = InheritanceFlags.None)
    {
        ArgumentNullException.ThrowIfNull(security);
        using WindowsIdentity self = WindowsIdentity.GetCurrent();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (SecurityIdentifier sid in new[] { self.User!, Administrators, LocalSystem })
        {
            security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl, within, PropagationFlags.None, AccessControlType.Allow));
        }
    }

    // The name of a stranger who owns it, and so may change who opens it;
    // null when nobody but its own accounts does.
    public static string? StrangerOwning(FileSystemSecurity security, SecurityIdentifier? account = null)
    {
        ArgumentNullException.ThrowIfNull(security);
        return security.GetOwner(typeof(SecurityIdentifier)) is SecurityIdentifier owner
            ? IsOurs(owner, account) ? null : WindowsAccount.Name(owner)
            : "nobody";
    }

    // The rules that give strangers any of these rights, inherited ones
    // included.
    public static IReadOnlyList<FileSystemAccessRule> RulesForStrangers(FileSystemSecurity security, FileSystemRights reach, SecurityIdentifier? account = null)
    {
        ArgumentNullException.ThrowIfNull(security);
        return [.. security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .Where(rule => rule.AccessControlType == AccessControlType.Allow && (rule.FileSystemRights & reach) != 0)
            .Where(rule => rule.IdentityReference is SecurityIdentifier sid && !IsOurs(sid, account) && !ItsOwner.Contains(sid))];
    }

    public static string Names(IEnumerable<FileSystemAccessRule> rules) =>
        string.Join(", ", rules.Select(rule => (SecurityIdentifier)rule.IdentityReference).Distinct().Select(WindowsAccount.Name));

    private static bool IsOurs(SecurityIdentifier sid, SecurityIdentifier? account)
    {
        using WindowsIdentity self = WindowsIdentity.GetCurrent();
        return sid == self.User || sid == account || sid == Administrators || sid == LocalSystem;
    }
}
