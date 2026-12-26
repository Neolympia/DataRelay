using DataRelay.WebStudio.Common;
using Xunit;

namespace DataRelay.WebStudio.Tests.Common;

public sealed class ChannelAddressTest
{
    // What the logs and the messages say to find the local channel is a full
    // path inside the channel's folder: elsewhere the socket's, on Windows
    // that of the file that names the pipe, whose own name changes at every
    // start. Risk: a reader told the name of a pipe that is no longer there,
    // or told of a pipe on a system that has a socket.
    [Fact]
    public void TheDescription_IsWhereThisSystemsChannelIsFound()
    {
        ChannelAddress address = ChannelAddress.Of(Path.GetTempPath());

        string expected = OperatingSystem.IsWindows()
            ? $"the named pipe that {Path.Combine(address.Folder, "datarelay.pipe")} names"
            : $"the socket {Path.Combine(address.Folder, "datarelay.sock")}";
        Assert.Equal(expected, address.Description);
    }
}
