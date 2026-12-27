using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Server.Kestrel.Transport.Sockets;
using Microsoft.Extensions.Options;

namespace DataRelay.WebStudio.Hosting;

// The page's ports, opened as soon as they are free. Any account of this
// computer can hold one first, by mistake or on purpose, and Kestrel would
// then end the whole process: the page is worth less than the stations, so
// they run and the port is tried again until it is given up. Any other fault
// (an address this computer does not have) still stops the start.
public sealed partial class PatientPorts(IOptions<SocketTransportOptions> options, ILoggerFactory loggers, ILogger<PatientPorts> logger)
    : IConnectionListenerFactory, IConnectionListenerFactorySelector
{
    private static readonly TimeSpan Retry = TimeSpan.FromSeconds(2);

    private readonly SocketTransportFactory _sockets = new(Alone(options.Value), loggers);

    private static IOptions<SocketTransportOptions> Alone(SocketTransportOptions options)
    {
        options.CreateBoundListenSocket = Bound;
        return Options.Create(options);
    }

    // On Windows any account's program may otherwise open a port already
    // open on every address on one address alone, this computer's own, and is
    // then the one to answer there: the passwords typed on this computer
    // would go to it. Elsewhere the system refuses a second one by itself.
    private static Socket Bound(EndPoint endpoint)
    {
        if (!OperatingSystem.IsWindows() || endpoint is not IPEndPoint address)
        {
            return SocketTransportOptions.CreateDefaultBoundListenSocket(endpoint);
        }

        var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { ExclusiveAddressUse = true };
        try
        {
            // IPv4 too, on every address.
            if (address.Address.Equals(IPAddress.IPv6Any))
            {
                socket.DualMode = true;
            }

            socket.Bind(address);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    // The local channel is none of these: it is a pipe or a socket file.
    public bool CanBind(EndPoint endpoint) => endpoint is IPEndPoint;

    public async ValueTask<IConnectionListener> BindAsync(EndPoint endpoint, CancellationToken cancellationToken = default)
    {
        try
        {
            return await _sockets.BindAsync(endpoint, cancellationToken);
        }
        catch (Exception exception) when (IsHeld(exception))
        {
            Log.Held(logger, (IPEndPoint)endpoint, exception.Message, (int)Retry.TotalSeconds, LocalListening.Variable, NetworkListening.Variable);
            return new Waiting((IPEndPoint)endpoint, _sockets, logger);
        }
    }

    // Windows says access denied of a port held for one program alone, or
    // set apart by the system. Elsewhere it is a port DataRelay's account may
    // not open: a mistake of the installation no wait puts right.
    private static bool IsHeld(Exception exception) =>
        exception is AddressInUseException or SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse }
        || (OperatingSystem.IsWindows() && exception is SocketException { SocketErrorCode: SocketError.AccessDenied });

    // A port somebody else holds: nobody is accepted until it is free.
    private sealed class Waiting(IPEndPoint endpoint, SocketTransportFactory sockets, ILogger logger) : IConnectionListener
    {
        private readonly CancellationTokenSource _stop = new();
        private volatile IConnectionListener? _bound;

        public EndPoint EndPoint => endpoint;

        public async ValueTask<ConnectionContext?> AcceptAsync(CancellationToken cancellationToken = default)
        {
            while (_bound is null)
            {
                try
                {
                    await Task.Delay(Retry, _stop.Token);
                    _bound = await sockets.BindAsync(endpoint, _stop.Token);
                }
                catch (OperationCanceledException) when (_stop.IsCancellationRequested)
                {
                    return null;
                }
                catch (Exception exception) when (exception is AddressInUseException or SocketException)
                {
                    continue;
                }

                // Stopped while it was being bound, when there was nothing
                // yet for UnbindAsync to close.
                if (_stop.IsCancellationRequested)
                {
                    await _bound.UnbindAsync(CancellationToken.None);
                    return null;
                }

                Log.Free(logger, endpoint);
            }

            return await _bound.AcceptAsync(cancellationToken);
        }

        public async ValueTask UnbindAsync(CancellationToken cancellationToken = default)
        {
            await _stop.CancelAsync();
            if (_bound is { } bound)
            {
                await bound.UnbindAsync(cancellationToken);
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            if (_bound is { } bound)
            {
                await bound.DisposeAsync();
            }

            _stop.Dispose();
        }
    }

    private static partial class Log
    {
        [LoggerMessage(6031, LogLevel.Error, "Another program holds {EndPoint} ({Reason}), so DataRelay's page does not answer there; the stations run all the same. What answers at that address is not DataRelay: type no password there. DataRelay tries again every {Seconds} seconds. Stop that program, or give the page another port in {Local}, or {Network} for the network.")]
        public static partial void Held(ILogger logger, IPEndPoint endPoint, string reason, int seconds, string local, string network);

        [LoggerMessage(6032, LogLevel.Warning, "{EndPoint} is free again: DataRelay's page answers there.")]
        public static partial void Free(ILogger logger, IPEndPoint endPoint);
    }
}
