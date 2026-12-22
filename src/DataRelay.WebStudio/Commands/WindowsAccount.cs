using System.Runtime.Versioning;
using System.Security.Principal;

namespace DataRelay.WebStudio.Commands;

// An account as a person reads it in a message: DOMAIN\name, or the bare SID
// of one this computer cannot name, such as a deleted account's.
[SupportedOSPlatform("windows")]
public static class WindowsAccount
{
    public static string Name(SecurityIdentifier sid)
    {
        ArgumentNullException.ThrowIfNull(sid);
        try
        {
            return sid.Translate(typeof(NTAccount)).Value;
        }
        catch (IdentityNotMappedException)
        {
            return sid.Value;
        }
    }
}
