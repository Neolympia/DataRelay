namespace DataRelay.Engine.Pieces;

// A probe ready to search. The engine walks the addresses and the networks
// and each call is about one of them, several calls under way at once, so how
// fast a search goes, how far it has got and when it stops are decided in one
// place, whatever the probe. One that cannot ask an address, or listen on a
// cable, leaves it null. Every device it gives back is one of a controller its
// bridges recognise; the rest it leaves out.
public interface IRunningProbe
{
    IDeviceProbe Probe { get; }

    IAddressProbing? Addresses { get; }

    ILinkProbing? Links { get; }
}
