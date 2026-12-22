using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace DataRelay.Engine.Search;

// The system's ARP table: a file on Linux, a call on Windows, and on any
// other system none, since a search goes on without it.
internal sealed class SystemMacTable : IMacTable
{
    private const string LinuxTable = "/proc/net/arp";

    // Flags of the Linux table: the entry holds a MAC that answered.
    private const int Complete = 0x2;

    // MIB_IPNETROW: index, length of the MAC, 8 bytes of it, address, type,
    // each number 4 bytes; before the rows, their count.
    private const int CountBytes = 4;
    private const int RowBytes = 24;
    private const int LengthAt = 4;
    private const int MacAt = 8;
    private const int AddressAt = 16;
    private const int TypeAt = 20;
    private const int MacBytes = 6;

    // The rows that hold a MAC: learnt, or set by hand.
    private const int Dynamic = 3;
    private const int Static = 4;

    private const uint Done = 0;
    private const uint BufferTooSmall = 122;

    private static readonly Lazy<TableCall> Table = new(() => Marshal.GetDelegateForFunctionPointer<TableCall>(
        NativeLibrary.GetExport(NativeLibrary.Load(Path.Combine(Environment.SystemDirectory, "iphlpapi.dll")), "GetIpNetTable")));

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate uint TableCall(byte[]? table, ref uint size, int order);

    public IReadOnlyList<(IPAddress Address, PhysicalAddress Mac)> Read()
    {
        if (OperatingSystem.IsWindows())
        {
            return Rows(WindowsTable());
        }

        try
        {
            return OperatingSystem.IsLinux() ? Lines(File.ReadAllLines(LinuxTable)) : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    // Address, hardware type, flags, MAC, mask and device, after a line of
    // headings.
    internal static IReadOnlyList<(IPAddress Address, PhysicalAddress Mac)> Lines(IEnumerable<string> lines)
    {
        List<(IPAddress, PhysicalAddress)> read = [];
        foreach (string line in lines.Skip(1))
        {
            if (line.Split(' ', StringSplitOptions.RemoveEmptyEntries) is [var ip, _, var flags, var hardware, ..]
                && IPAddress.TryParse(ip, out IPAddress? address)
                && flags.StartsWith("0x", StringComparison.Ordinal)
                && int.TryParse(flags.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int bits) && (bits & Complete) != 0
                && PhysicalAddress.TryParse(hardware, out PhysicalAddress? mac))
            {
                read.Add((address, mac));
            }
        }

        return read;
    }

    internal static IReadOnlyList<(IPAddress Address, PhysicalAddress Mac)> Rows(ReadOnlySpan<byte> table)
    {
        List<(IPAddress, PhysicalAddress)> read = [];
        if (table.Length < CountBytes)
        {
            return read;
        }

        uint count = MemoryMarshal.Read<uint>(table);
        ReadOnlySpan<byte> rows = table[CountBytes..];
        for (uint at = 0; at < count && rows.Length >= RowBytes; at++, rows = rows[RowBytes..])
        {
            if (MemoryMarshal.Read<int>(rows[LengthAt..]) == MacBytes && MemoryMarshal.Read<int>(rows[TypeAt..]) is Dynamic or Static)
            {
                read.Add((new IPAddress(rows.Slice(AddressAt, sizeof(uint))), new PhysicalAddress(rows.Slice(MacAt, MacBytes).ToArray())));
            }
        }

        return read;
    }

    // Asked for its size first; it may grow meanwhile, and then this read
    // gives nothing and the next one does.
    private static byte[] WindowsTable()
    {
        uint size = 0;
        if (Table.Value(null, ref size, 0) != BufferTooSmall)
        {
            return [];
        }

        byte[] table = new byte[size];
        return Table.Value(table, ref size, 0) == Done ? table : [];
    }
}
