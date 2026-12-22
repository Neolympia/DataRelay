using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using DataRelay.Engine.Pieces;

namespace DataRelay.Probes.Profinet;

// The device at an address, as PROFINET CM's endpoint mapper tells it to
// anyone who asks: a read, which opens no connection of PROFINET's.
internal sealed class CmLookup : IAddressProbing
{
    // On a plant network a device answers in milliseconds; a search asks
    // every address of a network, so one that keeps silent costs no more
    // than this.
    internal static readonly TimeSpan AnswerWait = TimeSpan.FromSeconds(1);

    // A device has an entry or two; one that goes on is making them up.
    internal const int MostCalls = 4;

    private static readonly IPEndPoint Anyone = new(IPAddress.Any, 0);

    private readonly IReadOnlyList<IProfinetBridge> _bridges;
    private readonly int _port;

    public CmLookup(IReadOnlyList<IProfinetBridge> bridges, int port)
    {
        _bridges = bridges;
        _port = port;
    }

    public TimeSpan Wait => (MostCalls * AnswerWait) + TimeSpan.FromSeconds(1);

    public async Task<IReadOnlyList<FoundDevice>> AtAsync(IPAddress address, IReadOnlyDictionary<string, string> fields, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(address);

        ct.ThrowIfCancellationRequested();
        if (address.AddressFamily != AddressFamily.InterNetwork)
        {
            return [];
        }

        ProfinetDevice? device = await DeviceAsync(new IPEndPoint(address, _port), ct);

        // A socket that failed as the search was stopped is still a stop.
        ct.ThrowIfCancellationRequested();
        return device is not null && RunningProfinet.Recognise(_bridges, device) is { } found
            ? [found with { Address = address }]
            : [];
    }

    // The first entry that says who the device is. The rest is asked for
    // too: the end of its entries is what frees the handle in the device.
    private static async Task<ProfinetDevice?> DeviceAsync(IPEndPoint mapper, CancellationToken ct)
    {
        // Not connected: DCE/RPC lets a device answer from another port.
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);

        // Drawn for each lookup, so a packet forged by a host that cannot
        // see the request has to guess it.
        var activity = new Guid(RandomNumberGenerator.GetBytes(16));
        byte[] buffer = new byte[CmMessage.MostBytes];
        ProfinetDevice? device = null;
        CmHandle handle = CmHandle.None;
        for (uint call = 0; call < MostCalls; call++)
        {
            if (await AskAsync(socket, mapper, activity, call, handle, buffer, ct) is not { } answer)
            {
                break;
            }

            device ??= answer.Device;
            handle = answer.Next;
            if (handle == CmHandle.None)
            {
                break;
            }
        }

        return device;
    }

    // The answer, or null when none came in time or the system would not
    // send there (a broadcast address in a range typed by hand).
    private static async Task<CmAnswer?> AskAsync(Socket socket, IPEndPoint mapper, Guid activity, uint call, CmHandle handle, byte[] buffer, CancellationToken ct)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
        wait.CancelAfter(AnswerWait);
        try
        {
            await socket.SendToAsync(CmMessage.Request(activity, call, handle), SocketFlags.None, mapper, wait.Token);
            while (true)
            {
                if (await ReceiveAsync(socket, buffer, wait.Token) is { } got
                    && ((IPEndPoint)got.RemoteEndPoint).Address.Equals(mapper.Address)
                    && CmMessage.Answer(buffer.AsSpan(0, got.ReceivedBytes), activity, call) is { } answer)
                {
                    return answer;
                }
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
        catch (SocketException)
        {
            return null;
        }
    }

    // A datagram, or null for one too large for the buffer, which is dropped.
    private static async Task<SocketReceiveFromResult?> ReceiveAsync(Socket socket, byte[] buffer, CancellationToken ct)
    {
        try
        {
            return await socket.ReceiveFromAsync(buffer, SocketFlags.None, Anyone, ct);
        }
        catch (SocketException tooLarge) when (tooLarge.SocketErrorCode == SocketError.MessageSize)
        {
            return null;
        }
    }
}
