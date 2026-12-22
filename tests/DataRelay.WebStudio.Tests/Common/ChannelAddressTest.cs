using DataRelay.WebStudio.Common;
using Xunit;

namespace DataRelay.WebStudio.Tests.Common;

public sealed class ChannelAddressTest
{
    // What the logs and the messages say to find the local channel is its
    // full address as the system writes it: on Windows the pipe's path,
    // \\.\pipe\ and its name; elsewhere the socket's path, inside the folder
    // of its own. Risk: a reader told the name of a pipe without where pipes
    // live, or told of a pipe on a system that has a socket.
    [Fact]
    public void TheDescription_IsTheFullAddressOfThisSystemsChannel()
    {
        ChannelAddress address = ChannelAddress.Of(Path.GetTempPath());

        string expected = OperatingSystem.IsWindows()
            ? $@"the named pipe \\.\pipe\{address.Name}"
            : $"the socket {Path.Combine(address.Folder!, "datarelay.sock")}";
        Assert.Equal(expected, address.Description);
    }
}
