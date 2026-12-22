using System.Security.Cryptography;
using DataRelay.Engine.Secrets;
using Xunit;

namespace DataRelay.Engine.Tests.Secrets;

#pragma warning disable CA1416 // Skipped where DPAPI does not exist
public sealed class DpapiKeyKeeperTests
{
    // Rule: a protected key opens back to the same bytes and does not hold them
    // in clear; tried with 32 recognisable bytes. Risk: a key readable in the
    // data folder would go with every copy of the folder and open every
    // credential.
    [Fact]
    public void AKey_OpensBack_AndIsNotInClear()
    {
        Assert.SkipWhen(!OperatingSystem.IsWindows(), "DPAPI exists on Windows only.");
        byte[] key = [.. Enumerable.Repeat((byte)0x5A, 32)];
        var keeper = new DpapiKeyKeeper();

        byte[] kept = keeper.Protect(key);

        Assert.Equal(-1, kept.AsSpan().IndexOf(key));
        Assert.Equal(key, keeper.Unprotect(kept));
    }

    // Rule: only a blob made for the data key opens as the data key; tried with
    // a real DPAPI blob of the same account made for another use, and with bytes
    // DPAPI never wrote. Risk: another program of the same account could plant a
    // key of its choosing, and read everything saved under it.
    [Fact]
    public void ABlobOfAnotherUse_DoesNotOpen()
    {
        Assert.SkipWhen(!OperatingSystem.IsWindows(), "DPAPI exists on Windows only.");
        var keeper = new DpapiKeyKeeper();
        byte[] other = ProtectedData.Protect(new byte[32], "Another use"u8.ToArray(), DataProtectionScope.CurrentUser);

        Assert.ThrowsAny<CryptographicException>(() => keeper.Unprotect(other));
        Assert.ThrowsAny<CryptographicException>(() => keeper.Unprotect([1, 2, 3]));
    }
}
#pragma warning restore CA1416
