using System.Collections.Concurrent;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Pieces;
using Opc.Ua;
using Opc.Ua.Client.Subscriptions;

namespace DataRelay.Protocols.OpcUa;

// Turns what the server publishes into what each start condition hears. The
// tags of one condition that came in one message are told together, or the
// condition would be judged on a trigger already up and an interlock not yet
// heard closed, although the message held both. A message may hold several
// values of one tag, in their order, and does not say which value of another
// tag each went with: every tag's first is told with the others' first, then
// the second with the second, so no pulse and no count is lost and an interlock
// that closed is known as early as it can be.
//
// Messages come one at a time, in order; tags come and go meanwhile.
internal sealed class WatchedItems(Func<Variant, PlcTag, object?> convert) : ISubscriptionNotificationMessageHandler
{
    private readonly ConcurrentDictionary<uint, Item> _items = new();

    // By the handle the client gave the monitored item.
    public void Add(uint handle, PlcTag tag, WatchedValuesHandler onValues) => _items[handle] = new Item(tag, onValues);

    public void Remove(uint handle) => _items.TryRemove(handle, out _);

    public ValueTask OnNotificationMessageAsync(SubscriptionNotificationMessage message, CancellationToken ct = default)
    {
        var published = new List<(uint, DataValue)>();
        foreach (SubscriptionNotificationPayload payload in message.Notifications)
        {
            foreach (DataValueChange change in payload.DataChanges)
            {
                published.Add((change.ClientHandle, change.Value));
            }
        }

        Hear(published);
        return ValueTask.CompletedTask;
    }

    internal void Hear(IReadOnlyList<(uint Handle, DataValue Value)> published)
    {
        var turns = new Dictionary<uint, int>();
        var heard = new List<Heard>(published.Count);
        foreach ((uint handle, DataValue value) in published)
        {
            if (!_items.TryGetValue(handle, out Item? item))
            {
                continue;
            }

            int turn = turns.GetValueOrDefault(handle);
            turns[handle] = turn + 1;
            heard.Add(new Heard(item.OnValues, turn, !item.Heard, Read(item.Tag, value)));
            item.Heard = true;
        }

        // A tag's first value ever is a baseline and never a change, so it is
        // told apart from the changes that came beside it, and before them.
        foreach (IGrouping<(WatchedValuesHandler OnValues, int Turn, bool IsFirst), WatchedValue> together in heard
            .OrderBy(value => value.Turn)
            .ThenByDescending(value => value.IsFirst)
            .GroupBy(value => (value.OnValues, value.Turn, value.IsFirst), value => value.Value))
        {
            together.Key.OnValues([.. together], together.Key.IsFirst);
        }
    }

    // Converted as a read converts, so a condition compares the same value a
    // read block would hand on: a DATE_AND_TIME's bytes are a new array at
    // every notification and never equal by reference. A bad status is no
    // value, whatever comes with it: a server may send the last one it had.
    private WatchedValue Read(PlcTag tag, DataValue value)
    {
        if (StatusCode.IsBad(value.StatusCode) || value.WrappedValue.IsNull)
        {
            return new WatchedValue(tag.Address, null, null);
        }

        try
        {
            return new WatchedValue(tag.Address, convert(value.WrappedValue, tag), null);
        }
        catch (TransactionException ex)
        {
            return new WatchedValue(tag.Address, null, ex.Error);
        }
    }

    private sealed class Item(PlcTag tag, WatchedValuesHandler onValues)
    {
        public PlcTag Tag { get; } = tag;

        public WatchedValuesHandler OnValues { get; } = onValues;

        public bool Heard { get; set; }
    }

    private readonly record struct Heard(WatchedValuesHandler OnValues, int Turn, bool IsFirst, WatchedValue Value);
}
