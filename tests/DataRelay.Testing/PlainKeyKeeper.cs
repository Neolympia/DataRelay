using DataRelay.Engine.Secrets;

namespace DataRelay.Testing;

// A keeper that protects nothing, so the encryption around it runs on every
// system; DpapiKeyKeeperTests covers the real one.
public sealed class PlainKeyKeeper : IDataKeyKeeper
{
    public byte[] Protect(byte[] key) => [.. key];

    public byte[] Unprotect(byte[] protectedKey) => [.. protectedKey];
}
