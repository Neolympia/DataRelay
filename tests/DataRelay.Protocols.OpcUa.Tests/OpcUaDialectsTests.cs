using Xunit;

namespace DataRelay.Protocols.OpcUa.Tests;

// The dialects OPC UA speaks, its bridges in the catalog.
public sealed class OpcUaDialectsTests
{
    // A bridge handed to OPC UA that is no OPC UA dialect is refused when the
    // protocol is prepared. Risk: a controller paired with OPC UA whose
    // stations then fail at every session, with nothing saying where its
    // tags are.
    [Fact]
    public void ABridgeThatIsNoDialect_IsRefused()
    {
        Assert.Throws<ArgumentException>(() => new OpcUaDialects([new TestBridge(OpcUaLinkConfig.Section, TestController.Instance.Name)]));
    }
}
