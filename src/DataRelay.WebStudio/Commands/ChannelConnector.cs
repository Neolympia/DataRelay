using System.IO.Pipes;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Commands;

// Opens the local channel of a data folder for a command, and makes sure what
// answers there is DataRelay before anything is sent, a password above all.
// On Windows pipes share one namespace on the machine, and any account may
// make a pipe of the channel's name while DataRelay is not running: the
// pipe's owner tells who made it. On Unix the socket's place is the proof:
// it lives in a folder of the data folder, so only whoever may write the data
// folder, DataRelay's own account or root, can have put it there.
public static class ChannelConnector
{
    // How long to wait for a free instance of the pipe while DataRelay
    // answers others: it opens a new one as soon as a client takes one.
    private static readonly TimeSpan BusyWait = TimeSpan.FromSeconds(10);

    public static async ValueTask<Stream> ConnectAsync(ChannelAddress address, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(address);
        return OperatingSystem.IsWindows() ? await PipeAsync(address, cancel) : await SocketAsync(address, cancel);
    }

    public static CommandException NotRunning(ChannelAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        return new CommandException(
            ExitCode.Unreachable,
            $"No DataRelay answers on {address.Description}: start DataRelay, or name its data folder in DATARELAY_DATA as its service does.");
    }

    private static CommandException Closed(ChannelAddress address) => new(
        ExitCode.Unreachable,
        $"Only DataRelay's own account and the system's administrators may open {address.Description}: run the command as one of them.");

    // The client lets the server learn who it is, which the audit log
    // records, but never act as it: Identification, not Impersonation.
    [SupportedOSPlatform("windows")]
    private static async Task<Stream> PipeAsync(ChannelAddress address, CancellationToken cancel)
    {
        // A pipe that does not exist would be waited for until the timeout.
        if (!Directory.EnumerateFiles(@"\\.\pipe\").Any(pipe => Path.GetFileName(pipe).Equals(address.Name, StringComparison.OrdinalIgnoreCase)))
        {
            throw NotRunning(address);
        }

        var pipe = new NamedPipeClientStream(".", address.Name, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        try
        {
            await ConnectAsync(pipe, address, cancel);
            CheckOwner(pipe, address);
            return pipe;
        }
        catch
        {
            await pipe.DisposeAsync();
            throw;
        }
    }

    [SupportedOSPlatform("windows")]
    private static async Task ConnectAsync(NamedPipeClientStream pipe, ChannelAddress address, CancellationToken cancel)
    {
        try
        {
            await pipe.ConnectAsync(BusyWait, cancel);
        }
        catch (UnauthorizedAccessException)
        {
            throw Closed(address);
        }
        catch (TimeoutException)
        {
            throw new CommandException(ExitCode.Unreachable, $"DataRelay kept every instance of {address.Description} busy for {BusyWait.TotalSeconds:0} s: try again in a moment.");
        }
        catch (IOException)
        {
            throw NotRunning(address);
        }
    }

    [SupportedOSPlatform("windows")]
    private static void CheckOwner(NamedPipeClientStream pipe, ChannelAddress address)
    {
        SecurityIdentifier? owner;
        try
        {
            owner = pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
        }
        catch (UnauthorizedAccessException)
        {
            throw Stranger(address, "an account that does not let this one read who owns it");
        }

        if (owner is null)
        {
            throw Stranger(address, "nobody");
        }

        using WindowsIdentity self = WindowsIdentity.GetCurrent();
        if (!Trusted(owner, self.User, DataFolderOwner(address.DataDirectory)))
        {
            throw Stranger(address, WindowsAccount.Name(owner));
        }
    }

    // The owners a pipe of DataRelay's may have: the system's administrators,
    // LocalSystem, a service's own account, which only an administrator
    // makes (a virtual account, NT SERVICE\..., included), the owner of the data
    // folder, which is DataRelay's own account wherever it runs as one, and
    // this command's account, which sends nothing it does not already have.
    // LocalService and NetworkService are not among them: many services of
    // lesser trust share them, and any could make the pipe while DataRelay
    // is stopped. The owner Windows gives the pipe under a real service is
    // not yet confirmed.
    [SupportedOSPlatform("windows")]
    public static bool Trusted(SecurityIdentifier owner, SecurityIdentifier? self, SecurityIdentifier? dataFolderOwner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        return owner.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid)
            || owner.IsWellKnown(WellKnownSidType.LocalSystemSid)
            || owner.Value.StartsWith("S-1-5-80-", StringComparison.Ordinal)
            || owner == self
            || owner == dataFolderOwner;
    }

    [SupportedOSPlatform("windows")]
    private static SecurityIdentifier? DataFolderOwner(string dataDirectory)
    {
        try
        {
            return new DirectoryInfo(dataDirectory).GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static CommandException Stranger(ChannelAddress address, string owner) => new(
        ExitCode.Unreachable,
        $"{address.Description} belongs to {owner}, neither DataRelay's account nor an administrator: nothing was sent to it.");

    private static async Task<Stream> SocketAsync(ChannelAddress address, CancellationToken cancel)
    {
        Socket? socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(address.Name), cancel);
            var stream = new NetworkStream(socket, ownsSocket: true);
            socket = null;
            return stream;
        }
        catch (SocketException exception)
        {
            throw exception.SocketErrorCode == SocketError.AccessDenied ? Closed(address) : NotRunning(address);
        }
        finally
        {
            socket?.Dispose();
        }
    }
}
