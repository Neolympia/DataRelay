using DataRelay.Engine.Dispatch;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Tests.Runtime;
using Xunit;

namespace DataRelay.Engine.Tests.Dispatch;

// The protocols compiled in, and the choice of one for each station.
public sealed class PlcProtocolsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly TestProtocol Other = new("other");

    // A station's session is opened by the protocol its link holds at work,
    // and by no other: a PLC asked over the wrong protocol would be sent
    // requests it cannot read.
    [Fact]
    public async Task ASession_IsOpenedByTheProtocolTheStationHolds()
    {
        var test = new FakePlcSessionFactory();
        var other = new FakePlcSessionFactory();
        var protocols = new PlcProtocols([new TestRunningProtocol(TestCatalog.Protocol, test), new TestRunningProtocol(Other, other)]);

        await using IPlcSession session = await protocols.ConnectAsync(TestTransaction.CreateStation().Plc with { Protocol = Other }, Ct);

        Assert.Equal((0, 1), (test.Attempts, other.Attempts));
    }

    // A station whose protocol is not at work is a registration forgotten,
    // said as such, never a session opened by another protocol in its place,
    // even one of the same name: a protocol is the piece, not its name.
    [Fact]
    public async Task AProtocolNotAtWork_IsSaid_NotReplaced()
    {
        var test = new FakePlcSessionFactory();
        var protocols = new PlcProtocols([new TestRunningProtocol(TestCatalog.Protocol, test)]);

        await Assert.ThrowsAsync<InvalidOperationException>(() => protocols.ConnectAsync(
            TestTransaction.CreateStation().Plc with { Protocol = Other }, Ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => protocols.ConnectAsync(
            TestTransaction.CreateStation().Plc with { Protocol = new TestProtocol(TestCatalog.Section) }, Ct));
        Assert.Equal(0, test.Attempts);
    }

    // One protocol at work twice is refused when registered: a station would
    // otherwise reach whichever came first, by the order of registration.
    [Fact]
    public void OneProtocolAtWorkTwice_IsRefused()
    {
        Assert.Throws<ArgumentException>(() => new PlcProtocols(
            [new TestRunningProtocol(Other, new FakePlcSessionFactory()), new TestRunningProtocol(Other, new FakePlcSessionFactory())]));
    }

    // What a protocol offers at work is told for the very piece, and of a
    // protocol not at work nothing is offered, even one of the same name: the
    // page would otherwise offer a length probe or certificates a station's
    // protocol does not have.
    [Fact]
    public void WhatAProtocolOffers_IsToldForThePieceAtWork()
    {
        var running = new TestRunningProtocol(TestCatalog.Protocol, new FakePlcSessionFactory());
        var protocols = new PlcProtocols([running]);

        Assert.Same(running, protocols.Of(TestCatalog.Protocol));
        Assert.Null(protocols.Of(new TestProtocol(TestCatalog.Section)));
    }
}
