using DataRelay.Engine.Pieces;
using DataRelay.Engine.Search;
using Xunit;
using static DataRelay.Engine.Tests.Search.SearchBench;

namespace DataRelay.Engine.Tests.Search;

public sealed class DeviceUnionTests
{
    private const string A = "020000000001";
    private const string B = "020000000002";

    private static int[][] Gathered(params FoundDevice[] devices) =>
        [.. DeviceUnion.Gather([.. devices.Select((device, at) => new Sighting(device, "probe", 0, at))])
            .Select(group => group.Select(sighting => sighting.Source).ToArray())];

    // Sightings that share a MAC, of any of the interfaces they say, are one
    // device, also through a third that shares one with each; devices keep
    // the order they were first seen in. Risk: a PLC of two interfaces
    // offered as two.
    [Fact]
    public void ASharedMac_IsOneDevice()
    {
        Assert.Equal([[0, 2, 3], [1]], Gathered(
            Device("10.0.0.1", A),
            Device("10.0.0.9", "020000000009"),
            Device("10.0.0.2", B),
            Device("10.0.0.3", "020000000003") with { OtherMacs = [Mac(A), Mac(B)] }));
    }

    // A sighting without a MAC is the device at its address, whichever was
    // seen first; two at one address under different MACs stay two. Risk: a
    // PLC seen by two probes offered twice, or two PLCs set to one address
    // shown as one, which hides the fault from whoever could mend it.
    [Fact]
    public void AnAddress_JoinsOnlyWhoeverSaysNoMac()
    {
        Assert.Equal([[0, 1], [2]], Gathered(Device("10.0.0.1"), Device("10.0.0.1", A), Device("10.0.0.1", B)));
        Assert.Equal([[0, 1]], Gathered(Device("10.0.0.1"), Device("10.0.0.1")));
    }

    // A neighbour known by its name alone is the one device of that name,
    // whatever its case, and itself when none or several go by it. Risk: a
    // PLC already found offered again as its neighbours see it, or a
    // neighbour given to the wrong one of two.
    [Fact]
    public void ABareName_IsTheOneDeviceOfThatName()
    {
        FoundDevice bare = Device(null, name: "PLC-1", of: "switch");

        Assert.Equal([[0, 1]], Gathered(bare, Device("10.0.0.1", A, "plc-1")));
        Assert.Equal([[0, 1], [2], [3]], Gathered(bare, bare, Device("10.0.0.1", A, "plc-1"), Device("10.0.0.2", B, "plc-1")));
        Assert.Equal([[0, 1]], Gathered(bare, bare));
    }

    // MACs of zeros or of a group say nothing of a device, and one
    // controller's device is never another's. Risk: every device that leaves
    // a MAC unset taken for one.
    [Fact]
    public void AMacNobodyHas_AndAnotherController_JoinNothing()
    {
        Assert.Equal([[0], [1]], Gathered(Device("10.0.0.1", "000000000000"), Device("10.0.0.2", "000000000000")));
        Assert.Equal([[0], [1]], Gathered(Device("10.0.0.1", "FFFFFFFFFFFF"), Device("10.0.0.2", "FFFFFFFFFFFF")));
        Assert.Equal([[0], [1]], Gathered(Device("10.0.0.1", A), Device("10.0.0.1", A) with { Controller = "Other" }));
    }
}
