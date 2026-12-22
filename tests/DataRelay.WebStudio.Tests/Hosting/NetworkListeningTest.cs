using System.Net;
using DataRelay.WebStudio.Hosting;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

public sealed class NetworkListeningTest
{
    // When the variable is missing or blank, nothing is opened to the network
    // and there is no error. The studio listens beyond this machine only when
    // asked to.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void NothingSet_OpensNothingToTheNetwork(string? text)
    {
        Assert.Null(NetworkListening.Parse(text, LocalListening.Default, out string? error));
        Assert.Null(error);
    }

    // A port alone, a wildcard, an address with or without a port and a
    // bracketed IPv6 address are all read as the endpoint they mean, with the
    // default port when none is given, and any port from 1 to 65535.
    // Otherwise the studio would listen somewhere other than where its owner
    // wrote.
    [Theory]
    [InlineData("5443", "::", 5443)]
    [InlineData("*:6000", "::", 6000)]
    [InlineData("10.0.5.12:6000", "10.0.5.12", 6000)]
    [InlineData("10.0.5.12", "10.0.5.12", NetworkListening.DefaultPort)]
    [InlineData("[fd00::5]:6000", "fd00::5", 6000)]
    [InlineData("1", "::", 1)]
    [InlineData("10.0.5.12:65535", "10.0.5.12", 65535)]
    public void AddressAndPort_AreReadTheWaysPeopleWriteThem(string text, string address, int port)
    {
        NetworkListening? listening = NetworkListening.Parse(text, LocalListening.Default, out _);

        Assert.Equal(new IPEndPoint(IPAddress.Parse(address), port), listening!.EndPoint);
    }

    // A value half understood would open a port nobody meant to open.
    [Theory]
    [InlineData("everywhere")]
    [InlineData("10.0.5.12:99999")]
    [InlineData("0")]
    public void WhatCannotBeUnderstood_StopsTheStart(string text)
    {
        Assert.Null(NetworkListening.Parse(text, LocalListening.Default, out string? error));
        Assert.StartsWith(NetworkListening.Variable, error, StringComparison.Ordinal);
    }

    // The network port cannot be the one the studio answers on locally,
    // whichever that is: both listeners would claim it and the start would
    // fail with a socket error instead of a sentence. A port free of the local
    // one is accepted, so the rule follows the local port, not the number 5100.
    [Theory]
    [InlineData(LocalListening.DefaultPort, "5100", false)]
    [InlineData(LocalListening.DefaultPort, "*:5100", false)]
    [InlineData(6100, "6100", false)]
    [InlineData(6100, "10.0.5.12:6100", false)]
    [InlineData(6100, "5100", true)]
    public void TheLocalPort_IsNotOpenedToTheNetwork(int localPort, string text, bool accepted)
    {
        NetworkListening? listening = NetworkListening.Parse(text, new LocalListening(localPort), out string? error);

        Assert.Equal(accepted, listening is not null);
        if (!accepted)
        {
            Assert.StartsWith(NetworkListening.Variable, error, StringComparison.Ordinal);
        }
    }
}
