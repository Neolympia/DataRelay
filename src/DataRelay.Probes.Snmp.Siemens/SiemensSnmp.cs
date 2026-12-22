using System.Text.RegularExpressions;
using DataRelay.Controllers.Siemens;
using DataRelay.Engine.Pieces;

namespace DataRelay.Probes.Snmp.Siemens;

// How a SIMATIC S7 CPU describes itself over SNMP, the bridge between the
// Siemens controller and the SNMP probe. A 1515F (V2.8) writes its sysDescr,
// and LLDP its system description, as
//   Siemens, SIMATIC S7, CPU 1515F-2 PN, 6ES7 515-2FM01-0AB0, HW: Version 3, FW: Version V2.8.3, S C-...
// its interfaces as "Siemens, SIMATIC S7, internal, X1" and its ports as
// "Siemens, SIMATIC S7, Ethernet Port, X1 P1R", and gives each LLDP port the
// id PROFINET writes, "port-001." and the interface's name of station.
public sealed partial class SiemensSnmp : ISnmpBridge
{
    public static readonly SiemensSnmp Instance = new();

    private const string Separator = ", ";
    private const string Maker = "Siemens";
    private const string Family = "SIMATIC S7";
    private const string Cpu = "CPU ";
    private const string FirmwareField = "FW:";
    private const string VersionWord = "Version";

    private SiemensSnmp()
    {
    }

    public string Probe => SnmpProbe.ProbeName;

    public string Controller => SiemensController.Instance.Name;

    // A CPU alone: a station is made of the CPU, and the peripherals, the
    // panels and the communication modules of the same maker, which write
    // another family or no "CPU", are not one.
    public FoundDevice? Recognise(SnmpSystem system)
    {
        ArgumentNullException.ThrowIfNull(system);

        string[] parts = system.Description?.Split(Separator) ?? [];
        if (parts.Length < 3 || parts[0] != Maker || parts[1] != Family || !parts[2].StartsWith(Cpu, StringComparison.Ordinal))
        {
            return null;
        }

        string? order = parts.Length > 3 && OrderNumber().IsMatch(parts[3]) ? parts[3] : null;
        return new FoundDevice(Controller, parts[2], order, Firmware(parts), NameOf(system), null, null);
    }

    // The last part of a description written as the controller's are:
    // "X1 P1R".
    public string? PortName(SnmpPort port)
    {
        ArgumentNullException.ThrowIfNull(port);

        string[] parts = port.Description?.Split(Separator) ?? [];
        return parts.Length >= 3 && parts[0] == Maker ? parts[^1] : null;
    }

    // "FW: Version V2.8.3" as "V2.8.3".
    private static string? Firmware(string[] parts)
    {
        string? field = parts.FirstOrDefault(part => part.StartsWith(FirmwareField, StringComparison.Ordinal));
        if (field is null)
        {
            return null;
        }

        string value = field[FirmwareField.Length..].Trim();
        value = value.StartsWith(VersionWord, StringComparison.Ordinal) ? value[VersionWord.Length..].Trim() : value;
        return value.Length > 0 ? value : null;
    }

    // The name of station of the interface the system was asked at, from the
    // id of one of that interface's ports; of any port when the interface is
    // not known, and the system's name when no port carries one.
    private string? NameOf(SnmpSystem system)
    {
        string? onInterface = system.Interface?.Split(Separator)[^1];
        SnmpPort? port = system.Ports.FirstOrDefault(port => onInterface is not null && PortName(port) is { } name && name.StartsWith(onInterface + " ", StringComparison.Ordinal) && StationName(port) is not null)
            ?? system.Ports.FirstOrDefault(port => StationName(port) is not null);
        return port is null ? system.Name : StationName(port);
    }

    private static string? StationName(SnmpPort port) =>
        PortId().Match(port.Id) is { Success: true } match ? match.Groups["name"].Value : null;

    // IEC 61158-6-10: "port-xyz" or "port-xyz-rstuv", a dot, the name of
    // station.
    [GeneratedRegex(@"^port-\d{3}(?:-\d{5})?\.(?<name>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex PortId();

    // "6ES7 515-2FM01-0AB0": the order numbers of SIMATIC S7.
    [GeneratedRegex(@"^6ES7 \d{3}-\w{5}-\w{4}$", RegexOptions.CultureInvariant)]
    private static partial Regex OrderNumber();
}
