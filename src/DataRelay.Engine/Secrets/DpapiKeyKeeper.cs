using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace DataRelay.Engine.Secrets;

// DPAPI for the account DataRelay runs as: only that account, on this machine,
// can open the key.
[SupportedOSPlatform("windows")]
public sealed class DpapiKeyKeeper : IDataKeyKeeper
{
    // Ties the protected key to this use, so no other DPAPI blob of the same
    // account can stand in for it.
    private static readonly byte[] Purpose = "DataRelay data key"u8.ToArray();

    public byte[] Protect(byte[] key) => ProtectedData.Protect(key, Purpose, DataProtectionScope.CurrentUser);

    public byte[] Unprotect(byte[] protectedKey) => ProtectedData.Unprotect(protectedKey, Purpose, DataProtectionScope.CurrentUser);
}
