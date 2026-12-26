using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

public sealed class LocalChannelTest : IDisposable
{
    private readonly string _data = Directory.CreateTempSubdirectory("datarelay-channel-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_data, recursive: true);

    // Every connection of the channel is marked as such by its listener, with
    // the system account at the other end: this computer's user on Windows,
    // a uid on Linux. Without the mark the channel's requests would carry no
    // address and pass for remote; without the account the log could not
    // tell which of the machine's users sent them.
    [Fact]
    public async Task AConnection_IsMarked_WithTheAccountAtTheOtherEnd()
    {
        LocalChannel channel = LocalChannel.Of(_data);
        await using WebApplication app = await BareAsync(channel);
        using HttpClient client = ChannelClient.For(channel);

        string origin = await client.GetStringAsync("/", Ct);

        string account = OperatingSystem.IsWindows() ? Environment.UserName : "uid ";
        Assert.StartsWith("local channel, ", origin, StringComparison.Ordinal);
        Assert.Contains(account, origin, StringComparison.OrdinalIgnoreCase);
    }

    // The same data folder gives the same channel, another folder another
    // one, spelt differently or not: a command finds the DataRelay of the
    // folder it is given, and two installations on one machine never meet.
    [Fact]
    public void ThePlace_ComesFromTheDataFolder()
    {
        string other = Path.Combine(_data, "other");

        Assert.Equal(LocalChannel.Of(_data).Address.Place, LocalChannel.Of(_data + Path.DirectorySeparatorChar).Address.Place);
        Assert.NotEqual(LocalChannel.Of(_data).Address.Place, LocalChannel.Of(other).Address.Place);
    }

    // On Windows the pipe admits the account DataRelay runs as, the system's
    // administrators and LocalSystem, and nobody else, and denies reading
    // and writing to whoever comes through the network: the default access
    // list of a pipe lets every user read it, the current user alone would
    // shut the administrators out of a service's channel, and an
    // administrator of another computer would count as this one. A client
    // through the network cannot be made on one computer, which Windows
    // answers with the caller's own account, so the list itself is checked.
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task OnWindows_ThePipe_AdmitsTheAccountTheAdministratorsAndTheSystemAlone()
    {
        Assert.SkipWhen(!OperatingSystem.IsWindows(), "A named pipe is Windows' channel.");
        LocalChannel channel = LocalChannel.Of(_data);
        await using WebApplication app = await BareAsync(channel);

        (IReadOnlySet<string> admitted, IReadOnlySet<string> denied) = Rules(channel);

        Assert.Equal(Expected(), admitted);
        Assert.Equal([$"{new SecurityIdentifier(WellKnownSidType.NetworkSid, null).Value}:{PipeAccessRights.ReadWrite}"], denied);
    }

    // On Windows the pipe's name is new each time DataRelay listens, and the
    // channel's file says the one in use and who owns it, so a pipe somebody
    // else holds, under any name used before, neither stops a start nor is
    // answered in DataRelay's place. A name that could be foreseen could be
    // taken by any account of the computer, which would keep the plant
    // stopped, or read the passwords the terminal's commands send.
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task OnWindows_ThePipesName_IsNewEachTime_AndNoOtherPipeStandsInItsWay()
    {
        Assert.SkipWhen(!OperatingSystem.IsWindows(), "A named pipe is Windows' channel.");
        LocalChannel channel = LocalChannel.Of(_data);
        await using (await BareAsync(channel))
        {
        }

        ChannelPipe before = ChannelPipe.Read(channel.Address.Place)!;
        await using var squatter = new NamedPipeServerStream(before.Name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances);

        Assert.Null(channel.WhyNotUsable());
        await using WebApplication app = await BareAsync(channel);
        using HttpClient client = ChannelClient.For(channel);

        Assert.NotEqual(before.Name, ChannelPipe.Read(channel.Address.Place)!.Name);
        Assert.StartsWith("local channel", await client.GetStringAsync("/", Ct), StringComparison.Ordinal);
    }

    // On Windows the pipe belongs to the account DataRelay runs as, whatever
    // owner Windows would have given it, and the file says that account: the
    // commands send nothing to a pipe of another owner. Left to Windows, an
    // administrator's pipe belongs to the whole group, and every command
    // would take DataRelay's own pipe for a stranger's.
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task OnWindows_ThePipe_BelongsToTheAccountItsFileSays()
    {
        Assert.SkipWhen(!OperatingSystem.IsWindows(), "A named pipe is Windows' channel.");
        LocalChannel channel = LocalChannel.Of(_data);
        await using WebApplication app = await BareAsync(channel);
        using WindowsIdentity self = WindowsIdentity.GetCurrent();
        ChannelPipe said = ChannelPipe.Read(channel.Address.Place)!;

        await using var client = new NamedPipeClientStream(".", said.Name, PipeDirection.InOut);
        await client.ConnectAsync(TimeSpan.FromSeconds(10), Ct);

        Assert.Equal(self.User, said.Owner);
        Assert.Equal(self.User, client.GetAccessControl().GetOwner(typeof(SecurityIdentifier)));
    }

    // On Linux the socket lives in a folder only DataRelay's account can
    // enter, set so even where it existed with wider rights, and a socket
    // left by a process that died, which nothing answers, is replaced. A
    // folder others could enter would open the channel to every user of the
    // machine; a socket left behind would stop every start after a crash.
    [Fact]
    [SupportedOSPlatform("linux")]
    public async Task OnLinux_TheSocket_IsInAPrivateFolder_AndOneLeftBehindIsReplaced()
    {
        Assert.SkipWhen(!OperatingSystem.IsLinux(), "A socket is the channel on Linux.");
        LocalChannel channel = LocalChannel.Of(_data);
        string folder = Path.GetDirectoryName(channel.Address.Place)!;
        Directory.CreateDirectory(folder);
        File.SetUnixFileMode(folder, (UnixFileMode)0b111_111_111);
        LeaveSocketBehind(channel.Address.Place);

        await using WebApplication app = await BareAsync(channel);
        using HttpClient client = ChannelClient.For(channel);

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(folder));
        Assert.StartsWith("local channel", await client.GetStringAsync("/", Ct), StringComparison.Ordinal);
    }

    // On Linux a socket of the channel that something still answers on stops
    // the start rather than being removed from under it: said before the
    // start as a refusal naming the socket, and refused by the bind all the
    // same.
    [Fact]
    public async Task OnLinux_ASocketThatAnswers_StopsTheStart()
    {
        Assert.SkipWhen(!OperatingSystem.IsLinux(), "A socket is the channel on Linux.");
        LocalChannel channel = LocalChannel.Of(_data);
        await using WebApplication first = await BareAsync(channel);

        Assert.Contains(channel.Address.Place, channel.WhyNotUsable(), StringComparison.Ordinal);
        await Assert.ThrowsAsync<IOException>(() => BareAsync(channel));
        using HttpClient client = ChannelClient.For(channel);
        Assert.StartsWith("local channel", await client.GetStringAsync("/", Ct), StringComparison.Ordinal);
    }

    // A data folder whose socket path would not fit a socket's address is
    // said at once, naming the path, rather than failing deep in the start;
    // the name of Windows' pipe never grows with the folder.
    [Fact]
    public void ASocketPathTooLong_IsSaid()
    {
        LocalChannel channel = LocalChannel.Of(Path.Combine(_data, new string('d', 120)));

        if (OperatingSystem.IsWindows())
        {
            Assert.Null(channel.WhyNotUsable());
        }
        else
        {
            Assert.Contains(channel.Address.Place, channel.WhyNotUsable(), StringComparison.Ordinal);
        }
    }

    // Without the web (--no-web) the studio listens on the local channel
    // alone, with its routes and without its page: no port is open, and the
    // first account made there needs no code, being made on this computer;
    // the log names the channel and the account in place of an address. A
    // port left open would break the promise of --no-web; refusing the
    // channel the first account would leave such an installation without one.
    [Fact]
    public async Task WithoutTheWeb_OnlyTheChannel_ServesTheRoutes()
    {
        await using StudioHost host = await StudioHost.StartAsync(web: false);
        HttpClient client = host.NewChannelClient();

        HttpResponseMessage page = await client.GetAsync("/", Ct);
        HttpResponseMessage setup = await StudioHost.PostAsync(client, "/api/access/setup", new { name = StudioHost.AdminName, password = StudioHost.AdminPassword });

        Assert.All(host.Urls, url => Assert.True(url.StartsWith("http://pipe:", StringComparison.Ordinal) || url.StartsWith("http://unix:", StringComparison.Ordinal), url));
        Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
        IReadOnlyList<AuditEntry> entries = await host.Audit.FindAsync(new AuditQuery(), Ct);
        Assert.Contains(entries, entry => entry.Actor.Address?.StartsWith("local channel, ", StringComparison.Ordinal) == true);
    }

    // A bare app on the channel, answering with where the request came from.
    private static async Task<WebApplication> BareAsync(LocalChannel channel)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        channel.Prepare(builder.WebHost);
        builder.WebHost.ConfigureKestrel(channel.ListenOn);
        WebApplication app = builder.Build();
        app.MapGet("/", (HttpContext context) => ThisComputer.Asked(context) ? ThisComputer.Origin(context) : "elsewhere");
        try
        {
            await app.StartAsync(Ct);
            return app;
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
    }

    // A socket bound at path and closed without being removed, as a process
    // that died leaves it.
    private static void LeaveSocketBehind(string path)
    {
        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        socket.Bind(new UnixDomainSocketEndPoint(path));
    }

    // Who the pipe's access list admits, and who it refuses.
    [SupportedOSPlatform("windows")]
    private static (HashSet<string> Admitted, HashSet<string> Denied) Rules(LocalChannel channel)
    {
        using var client = new NamedPipeClientStream(".", ChannelPipe.Read(channel.Address.Place)!.Name, PipeDirection.InOut);
        client.Connect(TimeSpan.FromSeconds(10));
        PipeAccessRule[] rules = [.. client.GetAccessControl()
            .GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
            .Cast<PipeAccessRule>()];
        return (
            [.. rules.Where(rule => rule.AccessControlType == AccessControlType.Allow).Select(rule => rule.IdentityReference.Value)],
            [.. rules.Where(rule => rule.AccessControlType == AccessControlType.Deny).Select(rule => $"{rule.IdentityReference.Value}:{rule.PipeAccessRights}")]);
    }

    [SupportedOSPlatform("windows")]
    private static HashSet<string> Expected()
    {
        using WindowsIdentity self = WindowsIdentity.GetCurrent();
        return
        [
            self.User!.Value,
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null).Value,
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null).Value
        ];
    }
}
