using Opc.Ua;
using Xunit;

namespace DataRelay.Protocols.OpcUa.Tests;

public sealed class BrowseCallsTests
{
    // A server that has no node at the address asked for says so with one of
    // two statuses, BadNodeIdUnknown or BadNodeIdInvalid, and only those two:
    // any other fault is the PLC being out of reach, not an address that is
    // gone. Risk: a PLC that did not answer reported as a tag that does not
    // exist, or a tag that is gone reported as a PLC down.
    [Theory]
    [InlineData(nameof(StatusCodes.BadNodeIdUnknown), true)]
    [InlineData(nameof(StatusCodes.BadNodeIdInvalid), true)]
    [InlineData(nameof(StatusCodes.Good), false)]
    [InlineData(nameof(StatusCodes.BadTimeout), false)]
    [InlineData(nameof(StatusCodes.BadNodeIdExists), false)]
    [InlineData(nameof(StatusCodes.BadNodeClassInvalid), false)]
    [InlineData(nameof(StatusCodes.BadAttributeIdInvalid), false)]
    public void ANodeIsUnknown_OnlyForTheTwoStatusesThatSayNoSuchNode(string status, bool unknown)
    {
        var code = (StatusCode)typeof(StatusCodes).GetField(status)!.GetValue(null)!;

        Assert.Equal(unknown, BrowseCalls.IsUnknownNode(code));
    }
}
