namespace DataRelay.Engine.Pieces;

// What a probe heard on a cable. LeftOut says that it stopped at the most it
// keeps, so a device may have answered and not be among these.
public sealed record HeardDevices(IReadOnlyList<FoundDevice> Devices, bool LeftOut)
{
    public static HeardDevices None { get; } = new([], LeftOut: false);
}
