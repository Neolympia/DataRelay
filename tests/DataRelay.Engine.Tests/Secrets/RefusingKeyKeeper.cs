using System.Security.Cryptography;
using DataRelay.Engine.Secrets;

namespace DataRelay.Engine.Tests.Secrets;

// A keeper that will not open anything, as on another machine or account.
internal sealed class RefusingKeyKeeper : IDataKeyKeeper
{
    public byte[] Protect(byte[] key) => [.. key];

    public byte[] Unprotect(byte[] protectedKey) => throw new CryptographicException("Not on this machine.");
}
