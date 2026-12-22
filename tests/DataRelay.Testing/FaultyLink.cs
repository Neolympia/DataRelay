using System.Net;
using System.Net.Sockets;

namespace DataRelay.Testing;

// A link on this computer in front of a real server, for a test to make the
// network fail as it fails in a plant while both ends stay the real ones.
// Slow: every piece of traffic held back by Latency, each way. Silent: a
// cable pulled, nothing passes and nobody is told, so only the ends' own
// timeouts notice; what was on its way is delivered once the cable is back,
// as TCP retransmits it.
public sealed class FaultyLink : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly string _host;
    private readonly int _port;
    private readonly CancellationTokenSource _closing = new();
    private readonly List<Socket> _sockets = [];
    private readonly Lock _gate = new();
    private readonly Task _accepting;
    private TaskCompletionSource _passing = Passing();
    private long _latencyTicks;
    private int _opened;

    public FaultyLink(string host, int port)
    {
        _host = host;
        _port = port;
        _listener.Start();
        _accepting = AcceptAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    // The connections the link has carried, so a test can tell a client
    // connected again.
    public int Opened => Volatile.Read(ref _opened);

    public TimeSpan Latency
    {
        get => TimeSpan.FromTicks(Interlocked.Read(ref _latencyTicks));
        set => Interlocked.Exchange(ref _latencyTicks, value.Ticks);
    }

    public void Silence()
    {
        lock (_gate)
        {
            if (_passing.Task.IsCompleted)
            {
                _passing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }
    }

    public void Restore()
    {
        lock (_gate)
        {
            _passing.TrySetResult();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _closing.CancelAsync();
        _listener.Stop();
        Restore();
        AbortAll();
        try
        {
            await _accepting;
        }
        catch (OperationCanceledException)
        {
            // Closing is how the loop ends.
        }

        _closing.Dispose();
    }

    // A reset rather than a close for every connection, as from a host that
    // is gone.
    private void AbortAll()
    {
        Socket[] open;
        lock (_gate)
        {
            open = [.. _sockets];
            _sockets.Clear();
        }

        foreach (Socket socket in open)
        {
            Abort(socket);
        }
    }

    private static TaskCompletionSource Passing()
    {
        var passing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        passing.SetResult();
        return passing;
    }

    private async Task AcceptAsync()
    {
        CancellationToken ct = _closing.Token;
        while (!ct.IsCancellationRequested)
        {
            Socket client;
            try
            {
                client = await _listener.AcceptSocketAsync(ct);
            }
            catch (SocketException) when (ct.IsCancellationRequested)
            {
                return;
            }

            _ = CarryAsync(client, ct);
        }
    }

    private async Task CarryAsync(Socket client, CancellationToken ct)
    {
        var server = new Socket(SocketType.Stream, ProtocolType.Tcp);
        lock (_gate)
        {
            _sockets.Add(client);
            _sockets.Add(server);
        }

        try
        {
            await server.ConnectAsync(_host, _port, ct);
            Interlocked.Increment(ref _opened);
            await Task.WhenAll(PumpAsync(client, server, ct), PumpAsync(server, client, ct));
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // One end went away or the link was reset: the other end is
            // ended too, as a broken connection ends for both.
        }
        finally
        {
            lock (_gate)
            {
                _sockets.Remove(client);
                _sockets.Remove(server);
            }

            Abort(client);
            Abort(server);
        }
    }

    private async Task PumpAsync(Socket from, Socket to, CancellationToken ct)
    {
        byte[] buffer = new byte[64 * 1024];
        while (true)
        {
            await WhilePulledAsync(ct);
            int read = await from.ReceiveAsync(buffer, ct);
            if (read == 0)
            {
                to.Shutdown(SocketShutdown.Send);
                return;
            }

            if (Latency > TimeSpan.Zero)
            {
                await Task.Delay(Latency, ct);
            }

            await WhilePulledAsync(ct);
            await to.SendAsync(buffer.AsMemory(0, read), ct);
        }
    }

    private Task WhilePulledAsync(CancellationToken ct)
    {
        Task passing;
        lock (_gate)
        {
            passing = _passing.Task;
        }

        return passing.WaitAsync(ct);
    }

    // A reset rather than a close, as from a host that is gone.
    private static void Abort(Socket socket)
    {
        try
        {
            socket.LingerState = new LingerOption(true, 0);
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            // Already closed.
        }

        socket.Dispose();
    }
}
