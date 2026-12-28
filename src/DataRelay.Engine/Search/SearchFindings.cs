using System.Net;
using System.Net.NetworkInformation;
using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Search;

// What one search saw and which protocols answered, read as devices. It is
// not safe across threads: the run that fills it guards it with its gate.
internal sealed class SearchFindings(SearchScope scope, int neighbours)
{
    // More than a plant's networks hold; past it, something is making
    // devices up.
    internal const int MostSightings = 4096;

    // Of those, what devices say of others: one device can name neighbours
    // without end, and must not take the place of those that answer for
    // themselves.
    internal const int MostNeighbours = MostSightings / 2;

    private readonly List<Sighting> _sightings = [];
    private readonly List<(string Controller, PlcAnswer Answer)> _answers = [];
    private readonly HashSet<(IPAddress Address, string Controller)> _knocked = [];
    private int _places;
    private int _neighbours;

    // Whether something seen was left out, the limits being reached.
    public bool LeftOut { get; private set; }

    public void LeaveOut() => LeftOut = true;

    // The devices kept; the one at the address asked takes the MAC this
    // computer's system reached that address at.
    public FoundDevice[] Keep(string probe, int rank, IReadOnlyList<FoundDevice> devices, int source, (IPAddress Asked, PhysicalAddress Mac)? reached)
    {
        // An address not set is written as zeros, and is none.
        FoundDevice[] kept = [.. devices.Where(HasRoom)
            .Select(found => IPAddress.Any.Equals(found.Address) ? found with { Address = null }
                : reached is (var asked, var mac) && asked.Equals(found.Address) && found.NeighbourOf is null ? With(found, mac)
                : found)];
        _sightings.AddRange(kept.Select(device => new Sighting(device, probe, rank, device.NeighbourOf is null ? source : neighbours)));
        return kept;
    }

    // Takes the place it finds.
    private bool HasRoom(FoundDevice device)
    {
        bool isNeighbour = device.NeighbourOf is not null;
        if (_places == MostSightings || (isNeighbour && _neighbours == MostNeighbours))
        {
            LeaveOut();
            return false;
        }

        _places++;
        _neighbours += isNeighbour ? 1 : 0;
        return true;
    }

    public void Answered(string controller, PlcAnswer answer) => _answers.Add((controller, answer));

    // Every protocol that speaks to the controller was asked at the address.
    public void Knocked(IPAddress address, string controller) => _knocked.Add((address, controller));

    // Where devices were seen that the search may ask, and the source each
    // address is of.
    public List<(IPAddress Address, string Controller, int Source)> Seen() =>
        [.. _sightings.SelectMany<Sighting, (IPAddress, string, int)>(sighting =>
            sighting.Device.Address is { } address && scope.SourceOf(address) is { } source ? [(address, sighting.Device.Controller, source)] : [])];

    // The devices, in the order they were first seen, and how many of them
    // each of the sources saw; usedBy gives the station whose PLC is at an
    // address.
    public (IReadOnlyList<SearchedDevice> Devices, int[] Found) Read(Func<IPAddress, string?> usedBy, int sources)
    {
        IReadOnlyList<IReadOnlyList<Sighting>> devices = DeviceUnion.Gather(_sightings);
        int[] found = [.. Enumerable.Range(0, sources).Select(source => devices.Count(device => device.Any(sighting => sighting.Source == source)))];
        return ([.. devices.Select(device => Device(device, usedBy))], found);
    }

    private static FoundDevice With(FoundDevice device, PhysicalAddress mac) => device switch
    {
        { Mac: null } => device with { Mac = mac },
        _ when device.Mac.Equals(mac) || device.OtherMacs.Contains(mac) => device,
        _ => device with { OtherMacs = [.. device.OtherMacs, mac] },
    };

    private SearchedDevice Device(IReadOnlyList<Sighting> sightings, Func<IPAddress, string?> usedBy)
    {
        // What a device says of itself goes before what another says of it.
        Sighting[] ordered = [.. sightings.OrderBy(sighting => sighting.IsNeighbour).ThenBy(sighting => sighting.Rank)];
        string controller = ordered[0].Device.Controller;
        IPAddress[] addresses = [.. ordered.Select(sighting => sighting.Device.Address).OfType<IPAddress>().Distinct()];

        // In the addresses' order, never in that of who answered first: a
        // station is offered the first, and one a device gives another must
        // not win a race with one a device answered for itself at.
        PlcAnswer[] answers = [.. addresses.SelectMany(at => _answers.Where(each => each.Controller == controller && each.Answer.Address.Equals(at))).Select(each => each.Answer)];
        IPAddress? address = answers.FirstOrDefault()?.Address
            ?? addresses.FirstOrDefault(each => scope.SourceOf(each) is not null)
            ?? addresses.FirstOrDefault();
        PhysicalAddress[] macs = [.. ordered
            .OrderBy(sighting => !Equals(sighting.Device.Address, address))
            .SelectMany(sighting => DeviceUnion.Macs(sighting.Device))
            .Distinct()];
        Sighting? neighbour = ordered[0].IsNeighbour ? ordered[0] : null;
        string? station = addresses.Select(usedBy).FirstOrDefault(name => name is not null);

        return new SearchedDevice(
            new FoundDevice(
                controller,
                First(device => device.Model),
                First(device => device.OrderNumber),
                First(device => device.Firmware),
                First(device => device.Name),
                address,
                macs.FirstOrDefault(),
                neighbour?.Device.NeighbourOf,
                neighbour?.Device.NeighbourPort)
            {
                OtherMacs = [.. macs.Skip(1)]
            },
            [.. addresses.Where(each => !each.Equals(address))],
            [.. ordered.Select(sighting => sighting.Probe).Distinct()],
            answers,
            State(addresses, controller, answers, station),
            station);

        string? First(Func<FoundDevice, string?> said) =>
            ordered.Select(sighting => said(sighting.Device)).FirstOrDefault(text => !string.IsNullOrWhiteSpace(text));
    }

    private DeviceState State(IPAddress[] addresses, string controller, PlcAnswer[] answers, string? station)
    {
        if (station is not null)
        {
            return DeviceState.Used;
        }

        if (addresses.Length == 0)
        {
            return DeviceState.NoAddress;
        }

        if (answers.Length > 0)
        {
            return DeviceState.Ready;
        }

        IPAddress[] reachable = [.. addresses.Where(address => scope.SourceOf(address) is not null)];
        return reachable.Length == 0 ? DeviceState.OutsideNetworks
            : reachable.All(address => _knocked.Contains((address, controller))) ? DeviceState.ProtocolOff
            : DeviceState.Untried;
    }
}
