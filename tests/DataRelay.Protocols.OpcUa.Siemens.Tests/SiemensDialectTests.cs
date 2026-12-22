using DataRelay.Controllers.Siemens;
using Xunit;

namespace DataRelay.Protocols.OpcUa.Siemens.Tests;

// The Siemens dialect among the dialects OPC UA speaks.
public sealed class SiemensDialectTests
{
    // A session speaks the dialect of its station's controller, and a
    // controller with none stops there instead of being read in another's.
    // Risk: a PLC's tags looked for where another kind of PLC keeps them.
    [Fact]
    public void For_GivesTheDialectOfTheControllerOrRefuses()
    {
        var dialects = new OpcUaDialects([SiemensDialect.Instance]);

        Assert.Same(SiemensDialect.Instance, dialects.For(SiemensController.Instance));
        Assert.Throws<ArgumentException>(() => dialects.For(TestController.Instance));
    }
}
