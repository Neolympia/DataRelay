using DataRelay.Engine.Pieces;

namespace DataRelay.Testing;

// A probe for the tests that are not about one way of finding devices: it
// asks addresses and listens on cables as it was given to, or does neither.
public sealed class TestProbe(string name = "test", IAddressProbing? addresses = null, ILinkProbing? links = null) : IDeviceProbe, IRunningProbe
{
    public string Name => name;

    // It has no text on the page, so its label is its title.
    public string Label => Title;

    public string Title => $"{name} probe";

    public IReadOnlyList<SectionField> Fields { get; init; } = [];

    public IReadOnlyList<ProbeObstacle> Obstacles => [];

    public IDeviceProbe Probe => this;

    public IAddressProbing? Addresses => addresses;

    public ILinkProbing? Links => links;

    public IRunningProbe Start(ProbeStart start) => this;
}
