using System.Net;
using DataRelay.Engine.Search;
using Xunit;
using static DataRelay.Engine.Tests.Search.SearchBench;

namespace DataRelay.Engine.Tests.Search;

public sealed class SearchScopeTests
{
    // Of a network every address a device may have is gone through but this
    // computer's own, the network's and its broadcast one; a network of two
    // has neither of those.
    [Fact]
    public void ANetwork_IsItsDevicesAddresses()
    {
        Assert.Equal(["10.0.0.1", "10.0.0.2", "10.0.0.4", "10.0.0.5", "10.0.0.6"], Network("10.0.0.3", 29).Addresses().Select(address => address.ToString()));
        Assert.Equal(["10.0.0.3"], Network("10.0.0.2", 31).Addresses().Select(address => address.ToString()));
    }

    // Of a larger network 1024 addresses are gone through, around this
    // computer's and never past the network's ends; the rest of it can still
    // be reached. Risk: a search of a /8 that takes days, or one that leaves
    // the network.
    [Theory]
    [InlineData("10.1.128.0", "10.1.126.0", "10.1.129.255")]
    [InlineData("10.1.0.5", "10.1.0.1", "10.1.4.0")]
    [InlineData("10.1.255.250", "10.1.251.255", "10.1.255.254")]
    public void ALargeNetwork_IsGoneThroughAroundThisComputer(string own, string first, string last)
    {
        SearchNetwork network = Network(own, 16);

        IPAddress[] addresses = [.. network.Addresses()];

        Assert.Equal((SearchRange.MostAddresses - 1, first, last), (addresses.Length, addresses[0].ToString(), addresses[^1].ToString()));
        Assert.True(network.Reaches(Ip("10.1.77.77")));
        Assert.False(network.Reaches(Ip("10.1.255.255")));
    }

    // Networks where no device can be are left out: loopback, an address that
    // is its own network (a prefix of 32) or the whole of the addresses (0),
    // IPv6, and the bridges to this computer's own containers and machines;
    // a virtual adapter by another name, as a PLC simulator's, and a
    // link-local network stay. Risk: a search that spends
    // its minutes on Docker, or that loses the simulator.
    [Theory]
    [InlineData("eth0", "192.168.1.5", 24, true)]
    [InlineData("vEthernet (Siemens)", "192.168.0.5", 24, true)]
    [InlineData("br-line3", "192.168.0.5", 24, true)]
    [InlineData("lo", "127.0.0.1", 8, false)]
    [InlineData("eth0", "169.254.3.4", 16, true)]
    [InlineData("tun0", "10.8.0.2", 32, false)]
    [InlineData("tun0", "10.8.0.2", 0, false)]
    [InlineData("eth0", "10.8.0.2", 31, true)]
    [InlineData("eth0", "0.0.0.0", 24, false)]
    [InlineData("eth0", "fd00::1", 24, false)]
    [InlineData("docker0", "172.17.0.1", 16, false)]
    [InlineData("br-0123456789ab", "172.18.0.1", 16, false)]
    [InlineData("virbr0", "192.168.122.1", 24, false)]
    [InlineData("vEthernet (Default Switch)", "172.20.0.1", 20, false)]
    [InlineData("vEthernet (WSL (Hyper-V firewall))", "172.21.0.1", 20, false)]
    public void ANetwork_IsOneWhereDevicesMayBe(string name, string address, int prefix, bool searched) =>
        Assert.Equal(searched, ComputerNetworks.Of("id", name, Mac("020000000099"), Ip(address), prefix) is not null);

    // This computer's own list is read without a fault, and every network it
    // gives holds the computer's address.
    [Fact]
    public void ThisComputersNetworks_AreRead() =>
        Assert.All(new ComputerNetworks().All(), network => Assert.True(network.Link.Network.Contains(network.Link.Address)));

    // A range is two IPv4 addresses written in full, in order, that devices
    // may have, 1024 of them at most: the first byte of an address a device
    // may have is from 1 to 223 but not 127 (tried at 0, 1, 127, 223 and
    // 224). Risk: a typing error that sweeps a plant, or a text read as
    // another address than the person meant.
    [Theory]
    [InlineData("10.0.7.1", "10.0.7.254", SearchRangeFault.None)]
    [InlineData("10.0.7.1", "10.0.7.1", SearchRangeFault.None)]
    [InlineData("10.0.0.0", "10.0.3.255", SearchRangeFault.None)]
    [InlineData("10.0.0.0", "10.0.4.0", SearchRangeFault.TooLong)]
    [InlineData("0.0.0.0", "255.255.255.255", SearchRangeFault.NotADevicesAddress)]
    [InlineData("1.0.0.0", "223.255.255.255", SearchRangeFault.TooLong)]
    [InlineData("10.0.7.9", "10.0.7.1", SearchRangeFault.Backwards)]
    [InlineData("10.7", "10.0.7.1", SearchRangeFault.NotADevicesAddress)]
    [InlineData("010.0.7.1", "10.0.7.1", SearchRangeFault.NotADevicesAddress)]
    [InlineData("10.0.7.1", null, SearchRangeFault.NotADevicesAddress)]
    [InlineData("plc", "10.0.7.1", SearchRangeFault.NotADevicesAddress)]
    [InlineData("fd00::1", "fd00::2", SearchRangeFault.NotADevicesAddress)]
    [InlineData("127.0.0.1", "127.0.0.9", SearchRangeFault.NotADevicesAddress)]
    [InlineData("169.254.0.1", "169.254.0.9", SearchRangeFault.None)]
    [InlineData("224.0.0.1", "224.0.0.9", SearchRangeFault.NotADevicesAddress)]
    [InlineData("0.0.0.1", "0.0.0.9", SearchRangeFault.NotADevicesAddress)]
    [InlineData("1.0.0.1", "1.0.0.9", SearchRangeFault.None)]
    [InlineData("223.0.0.1", "223.0.0.9", SearchRangeFault.None)]
    public void ARange_IsReadOrRefused(string? first, string? last, SearchRangeFault expected)
    {
        Assert.Equal(expected == SearchRangeFault.None, SearchRange.TryRead(first, last, out SearchRange? range, out SearchRangeFault fault));
        Assert.Equal((expected, expected == SearchRangeFault.None), (fault, range is not null));
    }

    // A range holds its first and its last address as much as the ones
    // between, and none beside them. Risk: the first address of a range, the
    // one a person usually types a PLC's own in, never asked or never counted
    // as in reach.
    [Fact]
    public void ARange_HoldsItsFirstAndItsLastAddress()
    {
        SearchRange range = Range("10.0.0.5", "10.0.0.9");

        Assert.True(range.Contains(Ip("10.0.0.5")));
        Assert.True(range.Contains(Ip("10.0.0.7")));
        Assert.True(range.Contains(Ip("10.0.0.9")));
        Assert.False(range.Contains(Ip("10.0.0.4")));
        Assert.False(range.Contains(Ip("10.0.0.10")));
    }

    // An address in two sources is asked once, for the first of them, and
    // this computer's own never, in a range either.
    [Fact]
    public void AnAddressInTwoSources_IsTheFirsts()
    {
        var scope = new SearchScope([Network("10.0.0.2", 30)], [Range("10.0.0.1", "10.0.0.4")]);

        Assert.Equal([(Ip("10.0.0.1"), 0), (Ip("10.0.0.3"), 1), (Ip("10.0.0.4"), 1)], scope.Addresses());
        Assert.Null(scope.SourceOf(Ip("10.0.0.2")));
        Assert.Equal((0, 1, (int?)null), (scope.SourceOf(Ip("10.0.0.1")), scope.SourceOf(Ip("10.0.0.4")), scope.SourceOf(Ip("10.0.0.5"))));
    }
}
