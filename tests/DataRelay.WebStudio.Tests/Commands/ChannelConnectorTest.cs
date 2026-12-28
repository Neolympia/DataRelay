using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.Principal;
using DataRelay.WebStudio.Commands;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Tests.Common;
using Xunit;

namespace DataRelay.WebStudio.Tests.Commands;

// What a command opens on Windows before it sends a password.
public sealed class ChannelConnectorTest : IDisposable
{
    private const string OnWindowsOnly = "Pipes have owners on Windows; elsewhere the socket's folder is its proof.";

    private readonly string _data = Directory.CreateTempSubdirectory("DataRelayConnector").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_data, recursive: true);

    // A command opens only the pipe the channel's file names, and only when
    // it belongs to the account the file says: one of the same name that
    // belongs to anybody else, a Windows service or an administrator
    // included, is refused before anything is sent. Whoever knew a name
    // DataRelay used before could make a pipe of it while DataRelay is
    // stopped, and would read the password meant for it.
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task OnlyThePipeOfTheAccountTheFileSays_IsOpened()
    {
        Assert.SkipWhen(!OperatingSystem.IsWindows(), OnWindowsOnly);
        ChannelAddress address = ChannelAddress.Of(_data);
        var mine = ChannelPipe.New();
        await using var pipe = new NamedPipeServerStream(mine.Name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances);

        mine.Write(address.Place);
        await using (await ChannelConnector.ConnectAsync(address, Ct))
        {
        }

        foreach (SecurityIdentifier account in new SecurityIdentifier[]
        {
            new("S-1-5-80-1000000001-1000000002-1000000003-1000000004-1000000005"),
            new(WellKnownSidType.BuiltinAdministratorsSid, null),
            new(WellKnownSidType.LocalSystemSid, null)
        })
        {
            await using var another = new NamedPipeServerStream(mine.Name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances);
            (mine with { Owner = account }).Write(address.Place);

            CommandException refused = await Assert.ThrowsAsync<CommandException>(async () => await ChannelConnector.ConnectAsync(address, Ct));
            Assert.Equal(ExitCode.Unreachable, refused.ExitCode);
            Assert.Contains("nothing was sent", refused.Message, StringComparison.Ordinal);
        }
    }

    // An account anybody at the computer may have, such as one made for the
    // service by hand, is believed only where nobody but it, the administrators
    // and the system can write: with the data folder, the channel's or the file
    // itself open to others, the command sends nothing, and says what to do; the
    // commands it gives for a folder do close it. An account no person runs a
    // program as is believed all the same. Risk: another user of the computer
    // naming a pipe of their own in the file, and reading the administrator's
    // password.
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task WhereOthersCanWrite_AnAccountAnybodyMayHave_IsNotBelieved()
    {
        Assert.SkipWhen(!OperatingSystem.IsWindows(), OnWindowsOnly);
        ChannelAddress address = ChannelAddress.Of(_data);

        // One the computer knows, or icacls would not take it.
        ChannelPipe mine = ChannelPipe.New() with { Owner = new(WellKnownSidType.BuiltinGuestsSid, null) };
        mine.Write(address.Place);
        Assert.Contains("not to DataRelay's account", await RefusalAsync(), StringComparison.Ordinal);

        UsersAccess.Give(address.Place);
        Assert.Contains($"{address.Place} can be changed by", await RefusalAsync(), StringComparison.Ordinal);
        mine.Write(address.Place);

        foreach (string folder in new[] { address.Folder, _data })
        {
            UsersAccess.Give(folder);
            string refused = await RefusalAsync();
            Assert.Contains($"{folder} can be changed by", refused, StringComparison.Ordinal);
            Assert.Contains("nothing was sent", refused, StringComparison.Ordinal);

            string commands = refused[refused.IndexOf("icacls", StringComparison.Ordinal)..];
            using Process run = Process.Start(new ProcessStartInfo("cmd.exe", $"/d /s /c \"{commands}\"") { CreateNoWindow = true, UseShellExecute = false })!;
            await run.WaitForExitAsync(Ct);
            Assert.Equal(0, run.ExitCode);
            Assert.Contains("not to DataRelay's account", await RefusalAsync(), StringComparison.Ordinal);
        }

        UsersAccess.Give(_data);
        (mine with { Owner = new("S-1-5-80-1000000001-1000000002-1000000003-1000000004-1000000005") }).Write(address.Place);
        Assert.Contains("not to DataRelay's account", await RefusalAsync(), StringComparison.Ordinal);

        // Each connection takes an instance of the pipe.
        async Task<string> RefusalAsync()
        {
            await using var pipe = new NamedPipeServerStream(mine.Name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances);
            return (await Assert.ThrowsAsync<CommandException>(async () => await ChannelConnector.ConnectAsync(address, Ct))).Message;
        }
    }

    // With no file, a file that says something else, or one that names a
    // pipe no longer there, a command finds no DataRelay and says so at
    // once. Waited for, a pipe that will never come would hold the command
    // for seconds; taken for a fault, it would not say to start DataRelay.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("DataRelay-1\nnot an account")]
    [InlineData("DataRelay-gone\nS-1-5-18")]
    public async Task WithoutAPipeToOpen_NoDataRelayIsFound(string? written)
    {
        Assert.SkipWhen(!OperatingSystem.IsWindows(), OnWindowsOnly);
        ChannelAddress address = ChannelAddress.Of(_data);
        if (written is not null)
        {
            Directory.CreateDirectory(address.Folder);
            await File.WriteAllTextAsync(address.Place, written, Ct);
        }

        CommandException refused = await Assert.ThrowsAsync<CommandException>(async () => await ChannelConnector.ConnectAsync(address, Ct));

        Assert.Equal(ExitCode.Unreachable, refused.ExitCode);
        Assert.Contains("No DataRelay answers", refused.Message, StringComparison.Ordinal);
    }
}
