using System.IO.Pipes;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Commands;

// Opens the local channel of a data folder for a command, and makes sure what
// answers there is DataRelay before anything is sent, a password above all.
// The channel's place is the proof: it lives in a folder of the data folder,
// so only whoever may write there, DataRelay's own account or an
// administrator, can have put it there. On Windows that place is a file, and
// the pipe it names has to belong to the account the file says: a pipe made
// under a name DataRelay used before does not. A data folder made by hand may
// let others write there too, and one of them could name a pipe of their own:
// an account anybody may have is believed only where nobody else can write.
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
        ChannelPipe named = Named(address);
        if (!IsBeyondOthers(named.Owner))
        {
            CheckPlace(address, named.Owner);
        }

        // A pipe that does not exist would be waited for until the timeout.
        if (!Directory.EnumerateFiles(@"\\.\pipe\").Any(pipe => Path.GetFileName(pipe).Equals(named.Name, StringComparison.OrdinalIgnoreCase)))
        {
            throw NotRunning(address);
        }

        var pipe = new NamedPipeClientStream(".", named.Name, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        try
        {
            await ConnectAsync(pipe, address, cancel);
            CheckOwner(pipe, named.Owner, address);
            return pipe;
        }
        catch
        {
            await pipe.DisposeAsync();
            throw;
        }
    }

    // An account no other person at the computer can run a program as: the
    // command's own, Windows' for services, and the one it makes for each
    // service (S-1-5-80, NT SERVICE).
    [SupportedOSPlatform("windows")]
    private static bool IsBeyondOthers(SecurityIdentifier account)
    {
        using WindowsIdentity self = WindowsIdentity.GetCurrent();
        return account == self.User
            || account.IsWellKnown(WellKnownSidType.LocalSystemSid)
            || account.IsWellKnown(WellKnownSidType.LocalServiceSid)
            || account.IsWellKnown(WellKnownSidType.NetworkServiceSid)
            || account.Value.StartsWith("S-1-5-80-", StringComparison.Ordinal);
    }

    [SupportedOSPlatform("windows")]
    private static void CheckPlace(ChannelAddress address, SecurityIdentifier account)
    {
        string looked = address.Folder;
        try
        {
            foreach (string folder in new[] { Path.GetDirectoryName(address.Folder)!, address.Folder })
            {
                looked = folder;
                if (PrivateFolder.ChangeableBy(folder, account) is var (who, commands))
                {
                    throw Open(folder, who, $"Close it from a terminal opened as administrator, then try again: {commands}");
                }
            }

            looked = address.Place;
            FileSecurity file = new FileInfo(address.Place).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
            IReadOnlyList<FileSystemAccessRule> rules = OwnAccess.RulesForStrangers(file, PrivateFolder.Writing, account);
            string? owner = OwnAccess.StrangerOwning(file, account);
            if (rules.Count > 0 || owner is not null)
            {
                throw Open(address.Place, owner ?? OwnAccess.Names(rules), "Start DataRelay again, which writes it anew.");
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            throw Open(looked, "accounts this one cannot read", "Run the command from a terminal opened as administrator.");
        }
    }

    private static CommandException Open(string place, string who, string what) => new(
        ExitCode.Unreachable,
        $"{place} can be changed by {who}, who could have put a program of their own in DataRelay's place: nothing was sent to it. {what}");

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

    // What the running DataRelay says its pipe is; none running when nothing
    // was ever said there.
    [SupportedOSPlatform("windows")]
    private static ChannelPipe Named(ChannelAddress address)
    {
        try
        {
            return ChannelPipe.Read(address.Place) ?? throw NotRunning(address);
        }
        catch (UnauthorizedAccessException)
        {
            throw Closed(address);
        }
        catch (IOException)
        {
            throw NotRunning(address);
        }
    }

    [SupportedOSPlatform("windows")]
    private static void CheckOwner(NamedPipeClientStream pipe, SecurityIdentifier expected, ChannelAddress address)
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

        if (owner != expected)
        {
            throw Stranger(address, owner is null ? "nobody" : WindowsAccount.Name(owner));
        }
    }

    private static CommandException Stranger(ChannelAddress address, string owner) => new(
        ExitCode.Unreachable,
        $"{address.Description} belongs to {owner}, not to DataRelay's account: nothing was sent to it.");

    private static async Task<Stream> SocketAsync(ChannelAddress address, CancellationToken cancel)
    {
        Socket? socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(address.Place), cancel);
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
