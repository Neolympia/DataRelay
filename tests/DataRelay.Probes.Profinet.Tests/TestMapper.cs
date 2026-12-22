using System.Net;
using System.Net.Sockets;

namespace DataRelay.Probes.Profinet.Tests;

// The other end of a lookup on a loopback port: it sends back to each
// request the datagrams given for it, so the lookup is tried over a real
// socket. It is no PLC: what it sends is a recording, or made up for a rule.
// Also compiled into the bridges' tests.
internal sealed class TestMapper : IDisposable
{
    private readonly UdpClient _udp = new(new IPEndPoint(IPAddress.Loopback, 0));
    private readonly UdpClient _other = new(new IPEndPoint(IPAddress.Loopback, 0));
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;

    // With fromAnotherPort the answers leave from a port nobody asked.
    public TestMapper(Func<byte[], IEnumerable<byte[]>> answer, bool fromAnotherPort = false)
    {
        _loop = Task.Run(() => LoopAsync(answer, fromAnotherPort ? _other : _udp));
    }

    public int Port => ((IPEndPoint)_udp.Client.LocalEndPoint!).Port;

    public List<byte[]> Requests { get; } = [];

    public void Dispose()
    {
        _stop.Cancel();
        _udp.Dispose();
        _other.Dispose();
        try
        {
            _loop.GetAwaiter().GetResult();
        }
        catch (Exception stopped) when (stopped is OperationCanceledException or ObjectDisposedException or SocketException)
        {
        }

        _stop.Dispose();
    }

    private async Task LoopAsync(Func<byte[], IEnumerable<byte[]>> answer, UdpClient from)
    {
        while (!_stop.IsCancellationRequested)
        {
            UdpReceiveResult received = await _udp.ReceiveAsync(_stop.Token);
            Requests.Add(received.Buffer);
            foreach (byte[] datagram in answer(received.Buffer))
            {
                await from.SendAsync(datagram, received.RemoteEndPoint, _stop.Token);
            }
        }
    }
}
