using System.Runtime.InteropServices;

namespace DataRelay.Probes.Profinet;

// The functions of libpcap, from the library Npcap installs. It is loaded
// from the system's own folder by its whole path, never searched for: a
// library planted elsewhere is not run.
internal sealed class NpcapLibrary
{
    // PCAP_ERRBUF_SIZE.
    public const int ErrorBytes = 256;

    // struct bpf_program: a count and a pointer.
    private const int ProgramBytes = 16;

    private const uint UnknownMask = 0xFFFFFFFF;

    private static readonly Lock Loading = new();
    private static NpcapLibrary? s_loaded;

    private readonly CompileCall _compile;
    private readonly SetFilterCall _setFilter;
    private readonly HandleCall _freeCode;

    private NpcapLibrary(IntPtr library)
    {
        FindAllDevices = Function<FindAllDevicesCall>(library, "pcap_findalldevs");
        FreeAllDevices = Function<HandleCall>(library, "pcap_freealldevs");
        OpenLive = Function<OpenLiveCall>(library, "pcap_open_live");
        DataLink = Function<DataLinkCall>(library, "pcap_datalink");
        SendPacket = Function<SendPacketCall>(library, "pcap_sendpacket");
        NextPacket = Function<NextPacketCall>(library, "pcap_next_ex");
        Close = Function<HandleCall>(library, "pcap_close");
        _compile = Function<CompileCall>(library, "pcap_compile");
        _setFilter = Function<SetFilterCall>(library, "pcap_setfilter");
        _freeCode = Function<HandleCall>(library, "pcap_freecode");
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int FindAllDevicesCall(out IntPtr devices, byte[] error);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void HandleCall(IntPtr handle);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate IntPtr OpenLiveCall(byte[] device, int mostBytes, int promiscuous, int waitMilliseconds, byte[] error);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int DataLinkCall(IntPtr capture);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int SendPacketCall(IntPtr capture, byte[] frame, int length);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int NextPacketCall(IntPtr capture, out IntPtr header, out IntPtr data);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int CompileCall(IntPtr capture, IntPtr program, byte[] filter, int optimize, uint mask);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SetFilterCall(IntPtr capture, IntPtr program);

    public FindAllDevicesCall FindAllDevices { get; }

    public HandleCall FreeAllDevices { get; }

    public OpenLiveCall OpenLive { get; }

    public DataLinkCall DataLink { get; }

    public SendPacketCall SendPacket { get; }

    public NextPacketCall NextPacket { get; }

    public HandleCall Close { get; }

    // Null while Npcap is not installed; looked for again at the next call,
    // so installing it needs no restart.
    public static NpcapLibrary? Load()
    {
        lock (Loading)
        {
            if (s_loaded is null
                && NativeLibrary.TryLoad(Path.Combine(Environment.SystemDirectory, "Npcap", "wpcap.dll"), out IntPtr library))
            {
                s_loaded = new NpcapLibrary(library);
            }

            return s_loaded;
        }
    }

    public bool TryFilter(IntPtr capture, byte[] filter)
    {
        IntPtr program = Marshal.AllocHGlobal(ProgramBytes);
        try
        {
            if (_compile(capture, program, filter, 1, UnknownMask) != 0)
            {
                return false;
            }

            bool set = _setFilter(capture, program) == 0;
            _freeCode(program);
            return set;
        }
        finally
        {
            Marshal.FreeHGlobal(program);
        }
    }

    private static T Function<T>(IntPtr library, string name) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(library, name));
}
