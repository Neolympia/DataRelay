using System.Globalization;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using DataRelay.WebStudio.Common;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Connections.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace DataRelay.WebStudio.Hosting;

// The way into DataRelay from the computer it runs on, without a network
// port: a named pipe on Windows, a Unix socket elsewhere, open in every phase
// of the start and with --no-web too. Only the account DataRelay runs as and
// the system's administrators can open it; whoever does still signs in with
// a DataRelay account, as on the page, but where nobody can: before the
// first account, with a data key that is locked or lost, and to recover an
// owner (OwnerRecovery). Where it is comes from the data folder
// (ChannelAddress).
public sealed class LocalChannel
{
    // The longest path a Unix socket takes, its final zero aside: Linux's
    // sun_path holds 108 bytes.
    private const int LongestSocketPath = 107;

    private LocalChannel(ChannelAddress address) => Address = address;

    public ChannelAddress Address { get; }

    public string Name => Address.Name;

    public string Description => Address.Description;

    public static LocalChannel Of(string dataDirectory) => new(ChannelAddress.Of(dataDirectory));

    // Null when the channel can be opened here; why not otherwise, which
    // stops the start: without the channel no command could reach DataRelay,
    // and a channel something else already answers on would be answered
    // beside DataRelay. Said here, before anything starts, so a service
    // manager reads a refusal rather than a fault to restart on; the bind
    // itself refuses a channel taken meanwhile all the same.
    public string? WhyNotUsable()
    {
        if (Address.Folder is not null && Encoding.UTF8.GetByteCount(Name) > LongestSocketPath)
        {
            return $"The local channel's socket would be {Name}, longer than the {LongestSocketPath.ToString(CultureInfo.InvariantCulture)} bytes a socket's path may hold: give DataRelay a data folder with a shorter path.";
        }

        return Taken() ? $"Another process already answers on the local channel, {Description}: stop it, then start DataRelay again." : null;
    }

    // On Windows a pipe of the name exists, whoever made it: looked up in the
    // list of pipes, which neither connects to it nor misses one whose
    // instances are all busy. On Unix something answers on the socket.
    private bool Taken()
    {
        if (OperatingSystem.IsWindows())
        {
            return Directory.EnumerateFiles(@"\\.\pipe\").Any(pipe => Path.GetFileName(pipe).Equals(Name, StringComparison.OrdinalIgnoreCase));
        }

        return File.Exists(Name) && Answers(Name);
    }

    [UnsupportedOSPlatform("windows")]
    private static bool Answers(string path)
    {
        using var probe = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            probe.Connect(new UnixDomainSocketEndPoint(path));
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    // What the transports need before the app is built: on Windows, the
    // pipe's own access list in place of the one that admits the current
    // user alone, since the system's administrators come in too.
    public void Prepare(IWebHostBuilder webHost)
    {
        ArgumentNullException.ThrowIfNull(webHost);
        if (OperatingSystem.IsWindows())
        {
            PipeSecurity access = PipeAccess();
            webHost.UseNamedPipes(options =>
            {
                options.CurrentUserOnly = false;
                options.PipeSecurity = access;
            });
        }
    }

    // On Windows Kestrel opens the pipe's first instance as the first of its
    // name, so a process that took the name before DataRelay stops the start
    // rather than being answered beside it.
    public void ListenOn(KestrelServerOptions kestrel)
    {
        ArgumentNullException.ThrowIfNull(kestrel);
        if (OperatingSystem.IsWindows())
        {
            kestrel.ListenNamedPipe(Name, Mark);
            return;
        }

        PrepareFolder();
        kestrel.ListenUnixSocket(Name, Mark);
    }

    // The socket lives in a folder of its own that only this account can
    // enter, set so before the socket exists: nobody else ever finds the
    // socket open, whatever the umask would have made of it, and root, the
    // system's administrator, enters any folder. A umask narrowed around the
    // bind would do it too, but the whole process shares it, and a folder
    // another thread made meanwhile would come out unusable. A socket left
    // by a process that died is removed only when nothing answers on it.
    [UnsupportedOSPlatform("windows")]
    private void PrepareFolder()
    {
        const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        Directory.CreateDirectory(Address.Folder!, OwnerOnly);
        File.SetUnixFileMode(Address.Folder!, OwnerOnly);
        if (!File.Exists(Name))
        {
            return;
        }

        if (Answers(Name))
        {
            throw new IOException($"Something already answers on the local channel at {Name}.");
        }

        File.Delete(Name);
    }

    // Every connection of the channel says so, with the account at its other
    // end, which no request can forge (ThisComputer). The account is read
    // when first asked: Windows tells a pipe's client only once something
    // was read from it, which a request has been by then.
    private static void Mark(ListenOptions listen) => listen.Use(next => connection =>
    {
        connection.Features.Set(new ChannelConnection(() => PeerOf(connection)));
        return next(connection);
    });

    private static string? PeerOf(ConnectionContext connection)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                return connection.Features.Get<IConnectionNamedPipeFeature>()?.NamedPipe is { } pipe ? PipeClient(pipe) : null;
            }

            return OperatingSystem.IsLinux() && connection.Features.Get<IConnectionSocketFeature>()?.Socket is { } socket
                ? PeerUid(socket)
                : null;
        }
        catch (Exception exception) when (exception is IOException or SocketException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception or System.Security.SecurityException or IdentityNotMappedException)
        {
            return null;
        }
    }

    // The client's account with its domain or computer, so a local account
    // and a domain one of the same name stay apart in the log. Read on a
    // thread of its own, with nothing of the request's context flowing to
    // it: run on the request's, the client's identification-level token
    // stays with the request's later work, and every file it opens after
    // that, the data key's included, is refused.
    [SupportedOSPlatform("windows")]
    private static string? PipeClient(NamedPipeServerStream pipe)
    {
        string? account = null;
        Exception? failed = null;
        var reader = new Thread(() =>
        {
            try
            {
                pipe.RunAsClient(() =>
                {
                    using WindowsIdentity client = WindowsIdentity.GetCurrent(TokenAccessLevels.Query);
                    account = client.Name;
                });
            }
            catch (Exception exception)
            {
                failed = exception;
            }
        });
        using (ExecutionContext.SuppressFlow())
        {
            reader.Start();
        }

        reader.Join();
        if (failed is not null)
        {
            // As if thrown here, for the caller's own catch.
            ExceptionDispatchInfo.Capture(failed).Throw();
        }

        return account;
    }

    // SO_PEERCRED: the process, user and group at the other end of a Unix
    // socket, as the kernel saw them when it connected.
    private static string? PeerUid(Socket socket)
    {
        const int SolSocket = 1;
        const int SoPeerCred = 17;
        Span<byte> credentials = stackalloc byte[12];
        if (socket.GetRawSocketOption(SolSocket, SoPeerCred, credentials) < credentials.Length)
        {
            return null;
        }

        // struct ucred { pid_t pid; uid_t uid; gid_t gid; }, in the machine's own order.
        uint uid = MemoryMarshal.Read<uint>(credentials[4..]);
        return $"uid {uid.ToString(CultureInfo.InvariantCulture)}";
    }

    // The account DataRelay runs as, the system's administrators, and
    // LocalSystem, as which an administrator's tools may run. Whoever comes
    // from another computer, administrator or not, is denied, since the
    // channel counts as this computer: a client through the network carries
    // NETWORK. Denied reading and writing only, so DataRelay started from
    // such a session (SSH, remoting) still opens its own pipe's further
    // instances.
    [SupportedOSPlatform("windows")]
    private static PipeSecurity PipeAccess()
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.ReadWrite, AccessControlType.Deny));
        using WindowsIdentity self = WindowsIdentity.GetCurrent();
        security.AddAccessRule(new PipeAccessRule(self.User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
        return security;
    }
}
