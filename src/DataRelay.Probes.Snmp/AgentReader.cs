using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Text;

namespace DataRelay.Probes.Snmp;

// Reads what an agent says of itself and of its neighbours: the system
// group first, which tells whether anything answers at all, then the
// interfaces, the LLDP ports and addresses and the LLDP neighbours, each a
// walk that keeps what it read when time is up or the agent falls silent.
internal static class AgentReader
{
    private const int MacLength = 6;

    // The columns of LLDP's neighbours read, both to walk them and to find
    // every row any of them has.
    private static readonly Oid[] NeighbourColumns = [Mib.RemChassisIdSubtype, Mib.RemChassisId, Mib.RemPortId, Mib.RemPortDesc, Mib.RemSysName, Mib.RemSysDesc];

    // Null when nothing answered the first request.
    public static async Task<SnmpAgent?> ReadAsync(SnmpSession session, IPAddress address, CancellationToken timeUp, CancellationToken ct)
    {
        SnmpResponse? system = await session.AskAsync(BerTag.GetRequest, [Mib.SysDescr, Mib.SysName], ct);
        if (system is { ErrorStatus: SnmpResponse.NoSuchName })
        {
            // Version 1 answers no value when one object is missing: an
            // agent without a name still has a description.
            system = await session.AskAsync(BerTag.GetRequest, [Mib.SysDescr], ct);
        }

        if (system is not { ErrorStatus: SnmpResponse.NoError } || system.Bindings.Count == 0)
        {
            return null;
        }

        string? description = Printable(system.Bindings[0]);
        string? name = system.Bindings.Count > 1 ? Printable(system.Bindings[1]) : null;

        SnmpTable interfaces = await ColumnWalk.WalkAsync(session, [Mib.IfDescr, Mib.IfPhysAddress], timeUp, ct);
        SnmpTable ports = await ColumnWalk.WalkAsync(session, [Mib.LocPortId, Mib.LocPortDesc], timeUp, ct);
        SnmpTable addresses = await ColumnWalk.WalkAsync(session, [Mib.LocManAddrIfSubtype, Mib.LocManAddrIfId], timeUp, ct);
        SnmpTable neighbours = await ColumnWalk.WalkAsync(session, NeighbourColumns, timeUp, ct);
        SnmpTable neighbourAddresses = await ColumnWalk.WalkAsync(session, [Mib.RemManAddrIfSubtype], timeUp, ct);

        string? ifIndex = InterfaceOf(addresses, address);
        Dictionary<string, SnmpPort> byNumber = [];
        foreach (string number in ports.Indexes(Mib.LocPortId))
        {
            byNumber[number] = new SnmpPort(Id(ports.Cell(Mib.LocPortId, number)!), Printable(ports.Cell(Mib.LocPortDesc, number)));
        }

        PhysicalAddress? mac = ifIndex is null ? null : Mac(interfaces.Cell(Mib.IfPhysAddress, ifIndex));
        PhysicalAddress[] macs = [.. interfaces.Indexes(Mib.IfPhysAddress)
            .Select(index => Mac(interfaces.Cell(Mib.IfPhysAddress, index)))
            .OfType<PhysicalAddress>()
            .Distinct()];
        string? onInterface = ifIndex is null ? null : Printable(interfaces.Cell(Mib.IfDescr, ifIndex));
        return new SnmpAgent(
            new SnmpSystem(description, name, onInterface, [.. byNumber.Values]),
            mac,
            macs,
            byNumber,
            Neighbours(neighbours, neighbourAddresses));
    }

    // The ifIndex of the interface the address is on, from the agent's own
    // LLDP addresses; null when none of them is this one.
    private static string? InterfaceOf(SnmpTable addresses, IPAddress address)
    {
        if (address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
        {
            return null;
        }

        string index = $"{Mib.AddressIpV4}.4.{string.Join('.', address.GetAddressBytes())}";
        return addresses.Cell(Mib.LocManAddrIfSubtype, index)?.Number == Mib.IfIndex
            && addresses.Cell(Mib.LocManAddrIfId, index)?.Number is int ifIndex
            ? ifIndex.ToString(CultureInfo.InvariantCulture)
            : null;
    }

    private static List<SnmpNeighbour> Neighbours(SnmpTable rows, SnmpTable addresses)
    {
        Dictionary<string, IPAddress> addressOf = [];
        foreach (string index in addresses.Indexes(Mib.RemManAddrIfSubtype))
        {
            // Time mark, local port and index of the row, then subtype,
            // length and the address itself.
            uint[] arcs = [.. index.Split('.').Select(arc => uint.Parse(arc, CultureInfo.InvariantCulture))];
            if (arcs.Length == 9 && arcs[3] == Mib.AddressIpV4 && arcs[4] == 4 && arcs[5..].All(arc => arc <= byte.MaxValue))
            {
                addressOf.TryAdd(string.Join('.', arcs[..3]), new IPAddress([.. arcs[5..].Select(arc => (byte)arc)]));
            }
        }

        List<SnmpNeighbour> neighbours = [];
        foreach (string row in NeighbourColumns.SelectMany(rows.Indexes).Distinct())
        {
            string[] arcs = row.Split('.');
            if (arcs.Length != 3)
            {
                continue;
            }

            SnmpBinding? portId = rows.Cell(Mib.RemPortId, row);
            SnmpPort[] port = portId is null ? [] : [new SnmpPort(Id(portId), Printable(rows.Cell(Mib.RemPortDesc, row)))];
            PhysicalAddress? mac = rows.Cell(Mib.RemChassisIdSubtype, row)?.Number == Mib.ChassisMac ? Mac(rows.Cell(Mib.RemChassisId, row)) : null;
            neighbours.Add(new SnmpNeighbour(
                new SnmpSystem(Printable(rows.Cell(Mib.RemSysDesc, row)), Printable(rows.Cell(Mib.RemSysName, row)), null, port),
                arcs[1],
                addressOf.GetValueOrDefault(row),
                mac));
        }

        return neighbours;
    }

    // A text an agent wrote, null when empty or not plain ASCII (an id
    // given as a MAC address, for one).
    private static string? Printable(SnmpBinding? binding) =>
        binding?.Tag == BerTag.OctetString && binding.Value.Length > 0 && binding.Value.All(b => b is >= 0x20 and < 0x7F)
            ? Encoding.ASCII.GetString(binding.Value)
            : null;

    // A port's id as text, or its bytes in hexadecimal when they are none.
    private static string Id(SnmpBinding binding) => Printable(binding) ?? Convert.ToHexString(binding.Value);

    private static PhysicalAddress? Mac(SnmpBinding? binding) =>
        binding?.Tag == BerTag.OctetString && binding.Value.Length == MacLength && binding.Value.Any(b => b != 0)
            ? new PhysicalAddress(binding.Value)
            : null;
}
