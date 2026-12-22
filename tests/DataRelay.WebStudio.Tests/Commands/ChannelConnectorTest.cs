using System.Runtime.Versioning;
using System.Security.Principal;
using DataRelay.WebStudio.Commands;
using Xunit;

namespace DataRelay.WebStudio.Tests.Commands;

// Who may own the pipe a command sends a password to.
public sealed class ChannelConnectorTest
{
    // A pipe of the channel's name owned by the administrators, LocalSystem,
    // a service's own account, the data folder's owner or the command's own
    // account is DataRelay's; one owned by any other account, by a group
    // every user is in, or by the accounts many lesser services share
    // (LocalService, NetworkService), is not, since any of them can make a
    // pipe of that name while DataRelay is stopped and would read the
    // password sent to it.
    [Fact]
    [SupportedOSPlatform("windows")]
    public void OnlyDataRelaysAccountsAndAdministrators_OwnItsPipe()
    {
        Assert.SkipWhen(!OperatingSystem.IsWindows(), "Pipes have owners on Windows; the Unix socket's folder is its proof.");
        SecurityIdentifier self = new("S-1-5-21-1000000001-1000000002-1000000003-1001");
        SecurityIdentifier dataOwner = new("S-1-5-21-1000000001-1000000002-1000000003-1002");
        SecurityIdentifier[] trusted =
        [
            new(WellKnownSidType.BuiltinAdministratorsSid, null),
            new(WellKnownSidType.LocalSystemSid, null),
            new("S-1-5-80-1000000001-1000000002-1000000003-1000000004-1000000005"),
            self,
            dataOwner
        ];
        SecurityIdentifier[] strangers =
        [
            new("S-1-5-21-1000000001-1000000002-1000000003-1003"),
            new(WellKnownSidType.BuiltinUsersSid, null),
            new(WellKnownSidType.WorldSid, null),
            new(WellKnownSidType.AuthenticatedUserSid, null),
            new(WellKnownSidType.InteractiveSid, null),
            new(WellKnownSidType.LocalServiceSid, null),
            new(WellKnownSidType.NetworkServiceSid, null)
        ];

        Assert.All(trusted, owner => Assert.True(ChannelConnector.Trusted(owner, self, dataOwner), owner.Value));
        Assert.All(strangers, owner => Assert.False(ChannelConnector.Trusted(owner, self, dataOwner), owner.Value));
        Assert.False(ChannelConnector.Trusted(dataOwner, self, dataFolderOwner: null));
    }
}
