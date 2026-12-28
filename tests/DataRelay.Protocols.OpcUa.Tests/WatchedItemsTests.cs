using DataRelay.Engine.Pieces;
using Opc.Ua;
using Xunit;

namespace DataRelay.Protocols.OpcUa.Tests;

// What the start conditions hear of one message the server published. The
// message is made here; that a real server's reaches this class is what the
// bench tests of the session show.
public sealed class WatchedItemsTests
{
    private const uint TriggerHandle = 1;
    private const uint InterlockHandle = 2;

    private static readonly PlcTag Trigger = new(TestProgram.Address("Trigger"), TestTypes.Small, null);
    private static readonly PlcTag Interlock = new(TestProgram.Address("Interlock"), TestTypes.Flag, null);

    private readonly List<string> _heard = [];
    private readonly WatchedItems _items = new((value, _) => value.AsBoxedObject());

    public WatchedItemsTests()
    {
        _items.Add(TriggerHandle, Trigger, Tell);
        _items.Add(InterlockHandle, Interlock, Tell);
    }

    // The tags of one condition that came in one message are told in one call,
    // the first message's as the baseline. Risk: a trigger judged before the
    // interlock that arrived beside it, and a run started past it.
    [Fact]
    public void WhatCameInOneMessage_IsToldTogether()
    {
        Publish((TriggerHandle, (short)0), (InterlockHandle, false));
        Publish((TriggerHandle, (short)1), (InterlockHandle, true));

        Assert.Equal(["first: Trigger=0 Interlock=False", "Trigger=1 Interlock=True"], _heard);
    }

    // Several values of one tag in one message are all told, in their order,
    // and another tag's go with the earliest of them. Tried with a trigger
    // raised and lowered beside an interlock that closed. Risk: a pulse or a
    // count lost because only the last value was looked at, or a pulse judged
    // on an interlock already heard closed.
    [Fact]
    public void SeveralValuesOfOneTag_AreAllTold_InTheirOrder()
    {
        Publish((TriggerHandle, (short)0), (InterlockHandle, false));
        Publish((TriggerHandle, (short)1), (TriggerHandle, (short)0), (InterlockHandle, true));

        Assert.Equal(["Trigger=1 Interlock=True", "Trigger=0"], _heard.Skip(1));
    }

    // A tag's first value is a baseline even in a message that carries another
    // tag's change, and is told before it; and a second value of the same
    // message is a change. Risk: what a tag already held taken for a request.
    [Fact]
    public void AFirstValue_BesideAChange_IsStillABaseline()
    {
        Publish((TriggerHandle, (short)0));
        Publish((TriggerHandle, (short)1), (InterlockHandle, true), (InterlockHandle, false));

        Assert.Equal(["first: Trigger=0", "first: Interlock=True", "Trigger=1", "Interlock=False"], _heard);
    }

    // A value with a bad status is no value, even when the server sends the
    // last one it had along with it. Risk: an interlock that can no longer be
    // read taken for still open, and a run started past it.
    [Fact]
    public void AValueWithABadStatus_IsNoValue()
    {
        _items.Hear([(InterlockHandle, new DataValue(new Variant(false), StatusCodes.BadNoCommunication))]);

        Assert.Equal(["first: Interlock="], _heard);
    }

    // A tag let go is told no more, also by a message already on its way.
    // Risk: a run started by a transaction that was taken away.
    [Fact]
    public void ATagLetGo_IsNotTold()
    {
        _items.Remove(TriggerHandle);

        Publish((TriggerHandle, (short)1));

        Assert.Empty(_heard);
    }

    private void Publish(params (uint Handle, object Value)[] values) =>
        _items.Hear([.. values.Select(value => (value.Handle, new DataValue(value.Value is bool flag ? new Variant(flag) : new Variant((short)value.Value))))]);

    private void Tell(IReadOnlyList<WatchedValue> heard, bool isFirst) =>
        _heard.Add((isFirst ? "first: " : "") + string.Join(' ', heard.Select(value => $"{(value.Address == Trigger.Address ? "Trigger" : "Interlock")}={value.Value}")));
}
