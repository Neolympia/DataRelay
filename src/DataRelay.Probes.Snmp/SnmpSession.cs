using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace DataRelay.Probes.Snmp;

// The requests to one agent, one at a time over one UDP socket, closed with
// the session so a search stopped halfway leaves nothing open. An answer is
// taken only from the agent's address (the socket is connected) and only
// for the request in flight (its id); anything else that arrives is
// dropped, malformed bytes included.
internal sealed class SnmpSession : IDisposable
{
    // On a plant network an agent answers in milliseconds; a search asks
    // every address of a network, so one that keeps silent costs no more
    // than this.
    public static readonly TimeSpan AnswerWait = TimeSpan.FromSeconds(1);

    // An answer to the few objects a request asks fits well within this; a
    // larger datagram is no answer of ours.
    private const int MostAnswerBytes = 8192;

    private readonly IPEndPoint _agent;
    private readonly Socket _socket;
    private readonly string _community;
    private readonly byte[] _buffer = new byte[MostAnswerBytes];

    // Started anywhere, so a late answer to an earlier session's request is
    // not taken for one of this session's, and one forged by a host that
    // cannot see the request has to guess it.
    private int _requestId = RandomNumberGenerator.GetInt32(1, int.MaxValue / 2);

    private bool _connected;

    public SnmpSession(IPEndPoint agent, string community)
    {
        _agent = agent;
        _community = community;
        _socket = new Socket(agent.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
    }

    // The answer, or null when none came in time, the agent's port is closed
    // or the system will not send there. A cancellation comes out as one.
    public async Task<SnmpResponse?> AskAsync(byte pdu, IReadOnlyList<Oid> oids, CancellationToken ct)
    {
        int id = ++_requestId;
        byte[] request = SnmpMessage.Request(pdu, _community, id, oids);
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
        wait.CancelAfter(AnswerWait);
        try
        {
            // Connected here and not in the constructor: Linux refuses a
            // broadcast address already at this point, not at the send.
            if (!_connected)
            {
                _socket.Connect(_agent);
                _connected = true;
            }

            await _socket.SendAsync(request, SocketFlags.None, wait.Token);
            while (true)
            {
                int received = await ReceiveAsync(wait.Token);
                if (received > 0 && Answer(_buffer.AsSpan(0, received), id) is { } answer)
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
            // The system reported the port or the host unreachable, or would
            // not send there at all (a broadcast address in a range typed by
            // hand): no agent there.
            return null;
        }
    }

    public void Dispose() => _socket.Dispose();

    // The size of a datagram, or 0 for one too large for the buffer, which
    // is dropped.
    private async Task<int> ReceiveAsync(CancellationToken ct)
    {
        try
        {
            return await _socket.ReceiveAsync(_buffer, SocketFlags.None, ct);
        }
        catch (SocketException tooLarge) when (tooLarge.SocketErrorCode == SocketError.MessageSize)
        {
            return 0;
        }
    }

    private static SnmpResponse? Answer(ReadOnlySpan<byte> data, int id)
    {
        try
        {
            SnmpResponse response = SnmpMessage.Response(data);
            return response.RequestId == id ? response : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
