using System.Text;
using DataRelay.Engine.Pieces;

namespace DataRelay.Probes.Profinet;

// Frames on Windows: through Npcap, when the computer already has it. Its
// licence does not let DataRelay bring it along.
internal sealed class NpcapAccess : IFrameAccess
{
    // As libpcap names a network of Windows, followed by its GUID.
    private const string DevicePrefix = @"\Device\NPF_";

    private const int NotPromiscuous = 0;
    private const int EthernetLink = 1;
    private const int WaitMilliseconds = 100;

    // PROFINET frames, and tagged ones of any type, which are told apart when
    // read; "vlan" last, as it moves where what follows it looks.
    private const string Filter = "ether proto 0x8892 or vlan";

    public ProbeObstacle? Obstacle()
    {
        if (NpcapLibrary.Load() is not { } npcap)
        {
            return FrameAccess.NpcapMissing;
        }

        // Limited to administrators, it lists no network to anyone else.
        if (npcap.FindAllDevices(out IntPtr devices, new byte[NpcapLibrary.ErrorBytes]) != 0 || devices == IntPtr.Zero)
        {
            return FrameAccess.NpcapRefused;
        }

        npcap.FreeAllDevices(devices);
        return null;
    }

    public IFrameChannel? Open(ProbeLink link)
    {
        if (NpcapLibrary.Load() is not { } npcap)
        {
            return null;
        }

        IntPtr capture = npcap.OpenLive(
            Terminated(DevicePrefix + link.Interface), DcpFrame.MostBytes, NotPromiscuous, WaitMilliseconds, new byte[NpcapLibrary.ErrorBytes]);
        if (capture == IntPtr.Zero)
        {
            return null;
        }

        if (npcap.DataLink(capture) != EthernetLink || !npcap.TryFilter(capture, Terminated(Filter)))
        {
            npcap.Close(capture);
            return null;
        }

        return new NpcapChannel(npcap, capture);
    }

    private static byte[] Terminated(string text) => Encoding.ASCII.GetBytes(text + '\0');
}
