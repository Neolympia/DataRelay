using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Pieces;
using Xunit;

namespace DataRelay.Protocols.OpcUa.Tests;

// The overclock's reader stands in for a subscription, so each watched tag
// must hear what a subscription would tell it: its first value once, then
// each change, and nothing from a read that failed. The read is a fake that
// answers what the test set; the bench tests try the real server.
public sealed class OverclockReaderTests : IAsyncDisposable
{
    private static readonly PlcTag Start = new(TestProgram.Address("Start"), TestTypes.Small, null);
    private static readonly PlcTag Other = new(TestProgram.Address("Other"), TestTypes.Small, null);
    private static readonly TransactionError Month13 = new(ErrorCode.ValueNotConvertible, "\"Start\": no such moment");

    private readonly Plc _plc = new();
    private readonly RecordingLogger _log = new();

    // A reader watching Start alone, which most tests need.
    private readonly OverclockReader _reader;
    private readonly Heard _heard = new();

    public OverclockReaderTests()
    {
        _reader = new OverclockReader(_plc.ReadAsync, _log);
        _reader.Watch([Start], _heard.Handler);
    }

    public ValueTask DisposeAsync() => _reader.DisposeAsync();

    // A tag hears its first reading as a subscription's first notification
    // would tell it, then only the readings that differ from the last it heard,
    // each once. A reader that told every read would make a level condition
    // start at every tick, and one that missed the first reading would take a
    // start already true for a new edge. Tried with 0 read three times, then 1
    // read twice.
    [Fact]
    public async Task FirstReading_IsHeard_ThenOnlyChanges()
    {
        _plc.Holds(Start, (short)0);
        await ReadAsync(_reader, times: 3);
        _plc.Holds(Start, (short)1);
        await ReadAsync(_reader, times: 2);

        Assert.Equal([((short)0, null, true), ((short)1, null, false)], _heard.Calls);
    }

    // A read that fails tells nobody anything, so it starts nothing, and it
    // is logged once until a read succeeds again, which is logged too; the
    // change made meanwhile arrives with the first good read. A failed read
    // taken for a change would start a run on a value never seen, and one
    // logged at every tick would bury the log at 200 reads a second. Tried
    // with three failed reads, then one good one.
    [Fact]
    public async Task FailedRead_TellsNothing_AndIsLoggedOnceUntilReadsSucceed()
    {
        _plc.Holds(Start, (short)0);
        await ReadAsync(_reader, times: 1);

        _plc.Fails = true;
        _plc.Holds(Start, (short)1);
        await ReadAsync(_reader, times: 3);
        Assert.Single(_heard.Calls);

        _plc.Fails = false;
        await ReadAsync(_reader, times: 1);

        Assert.Equal([((short)0, null, true), ((short)1, null, false)], _heard.Calls);
        Assert.Equal([2107, 2108], _log.Events);
    }

    // A read that throws what no read should, a bug and not a failed read,
    // is logged once with what it threw until a read succeeds, and the reads
    // go on, a cancellation nobody asked for included. Tried at 5 ms with
    // reads that throw until told otherwise. Risk: a reader that ends at the
    // first such read, after which no overclocked transaction starts and
    // nobody is told.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AReadThatThrows_IsLoggedOnce_AndTheReadsGoOn(bool cancellation)
    {
        await using OverclockReader reader = new(_plc.ReadAsync, _log);
        var heard = new Heard();
        await using IAsyncDisposable _ = reader.Watch([Start], heard.Handler);
        _plc.Holds(Start, (short)0);
        _plc.Crash = cancellation ? new OperationCanceledException("The client gave up.") : new InvalidOperationException("Nobody translated this one.");

        reader.Start(TimeSpan.FromMilliseconds(5));
        await Eventually.TrueAsync(() => _plc.Reads >= 3);
        _plc.Crash = null;
        await Eventually.TrueAsync(() => heard.Calls.Count == 1);

        Assert.Equal([2112, 2108], _log.Events);
    }

    // A tag with no value arrives as null and one its type cannot hold as
    // null with its error, each once however many reads find it so, as a
    // subscription's notification tells them. Tried with 3, then no value,
    // then a date of month 13 read twice, then 3 again.
    [Fact]
    public async Task Reading_WithoutAValueOrUnreadable_ArrivesAsASubscriptionTellsIt()
    {
        _plc.Holds(Start, (short)3);
        await ReadAsync(_reader, times: 1);
        _plc.Holds(Start, null);
        await ReadAsync(_reader, times: 1);
        _plc.HoldsUnreadable(Start, Month13);
        await ReadAsync(_reader, times: 2);
        _plc.Holds(Start, (short)3);
        await ReadAsync(_reader, times: 1);

        Assert.Equal(
            [((short)3, null, true), (null, null, false), (null, Month13, false), ((short)3, null, false)],
            _heard.Calls);
    }

    // Every watched tag goes in the one read of a tick, and a tag let go is
    // neither read nor told again, while the others are; a tag kept after
    // its transaction was disarmed would start a run that no longer exists.
    // Tried with two tags, one let go.
    [Fact]
    public async Task TagLetGo_IsNoLongerReadNorTold()
    {
        await using OverclockReader reader = new(_plc.ReadAsync, _log);
        var start = new Heard();
        var other = new Heard();
        IAsyncDisposable watchedStart = reader.Watch([Start], start.Handler);
        await using IAsyncDisposable _ = reader.Watch([Other], other.Handler);
        _plc.Holds(Start, (short)0);
        _plc.Holds(Other, (short)0);
        await ReadAsync(reader, times: 1);
        Assert.Equal([Start, Other], _plc.LastRead);

        await watchedStart.DisposeAsync();
        _plc.Holds(Start, (short)1);
        _plc.Holds(Other, (short)1);
        await ReadAsync(reader, times: 1);

        Assert.Equal([Other], _plc.LastRead);
        Assert.Single(start.Calls);
        Assert.Equal(2, other.Calls.Count);
    }

    // What one read finds changed in the tags of one condition is told in one
    // call, their first values included, and a tag that did not change is left
    // out of it; another condition hears its own alone. Risk: a trigger judged
    // before the interlock that the same read found closed, and a run started
    // past it.
    [Fact]
    public async Task WhatOneReadFinds_IsToldTogether()
    {
        await using OverclockReader reader = new(_plc.ReadAsync, _log);
        var both = new Heard();
        var alone = new Heard();
        reader.Watch([Start, Other], both.Handler);
        reader.Watch([Other], alone.Handler);
        _plc.Holds(Start, (short)0);
        _plc.Holds(Other, (short)0);
        await ReadAsync(reader, times: 1);
        _plc.Holds(Start, (short)1);
        _plc.Holds(Other, (short)2);
        await ReadAsync(reader, times: 1);
        _plc.Holds(Other, (short)3);
        await ReadAsync(reader, times: 1);

        Assert.Equal([2, 2, 1], both.Together);
        Assert.Equal([((short)0, null, true), ((short)0, null, true), ((short)1, null, false), ((short)2, null, false), ((short)3, null, false)], both.Calls);
        Assert.Equal([((short)0, null, true), ((short)2, null, false), ((short)3, null, false)], alone.Calls);
    }

    // Started, the reader reads at its interval but never two reads at once:
    // the next waits for the one in flight, so a slow PLC is not sent a pile
    // of requests, and the ticks missed meanwhile are skipped. Once disposed
    // it reads no more. Tried at 5 ms with a read held for 100 ms.
    [Fact]
    public async Task Reads_NeverOverlap_AndStopWithTheReader()
    {
        OverclockReader reader = new(_plc.ReadAsync, _log);
        await using IAsyncDisposable _ = reader.Watch([Start], new Heard().Handler);
        _plc.Holds(Start, (short)0);
        _plc.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        reader.Start(TimeSpan.FromMilliseconds(5));
        await Eventually.TrueAsync(() => _plc.Reads == 1);
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Equal(1, _plc.Reads);

        _plc.Hold.SetResult();
        await Eventually.TrueAsync(() => _plc.Reads > 3);
        await reader.DisposeAsync();
        int reads = _plc.Reads;
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal(reads, _plc.Reads);
    }

    // A tag let go while a read of it is in flight is not told what that
    // read finds: the reading that was on its way when the transaction was
    // disarmed arrives to nobody. Tried by letting the tag go while the read
    // is held, then letting the read finish. Risk: a start condition
    // started by a value that arrives after its transaction stopped
    // listening, a run begun against a station being replaced.
    [Fact]
    public async Task ATagLetGoDuringARead_IsNotToldWhatTheReadFinds()
    {
        await using OverclockReader reader = new(_plc.ReadAsync, _log);
        var heard = new Heard();
        IAsyncDisposable watched = reader.Watch([Start], heard.Handler);
        _plc.Holds(Start, (short)1);
        _plc.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task read = reader.ReadOnceAsync(TestContext.Current.CancellationToken);
        await Eventually.TrueAsync(() => _plc.Reads == 1);
        await watched.DisposeAsync();
        _plc.Hold.SetResult();
        await read;

        Assert.Empty(heard.Calls);
    }

    private static async Task ReadAsync(OverclockReader reader, int times)
    {
        for (int i = 0; i < times; i++)
        {
            await reader.ReadOnceAsync(TestContext.Current.CancellationToken);
        }
    }

    // What the PLC holds, as the reader's read finds it.
    private sealed class Plc
    {
        private readonly Dictionary<string, WatchedValue> _held = [];
        private int _reads;

        public bool Fails { get; set; }

        // Thrown by every read while set, as a bug would.
        public Exception? Crash { get; set; }

        // While set and not completed, a read waits for it.
        public TaskCompletionSource? Hold { get; set; }

        public IReadOnlyList<PlcTag> LastRead { get; private set; } = [];

        public int Reads => Volatile.Read(ref _reads);

        public void Holds(PlcTag tag, object? value) => _held[tag.Address] = new WatchedValue(tag.Address, value, null);

        public void HoldsUnreadable(PlcTag tag, TransactionError error) => _held[tag.Address] = new WatchedValue(tag.Address, null, error);

        public async Task<IReadOnlyList<WatchedValue>> ReadAsync(IReadOnlyList<PlcTag> tags, CancellationToken ct)
        {
            Interlocked.Increment(ref _reads);
            LastRead = tags;
            if (Hold is { } hold)
            {
                await hold.Task.WaitAsync(ct);
            }

            if (Crash is { } crash)
            {
                throw crash;
            }

            // A fresh box at every read, as a real read hands over, so a
            // reader that compared by reference would see a change each time.
            return Fails
                ? throw new TransactionException(new TransactionError(ErrorCode.PlcReadFailed, "BadTimeout"))
                : [.. tags.Select(tag => _held[tag.Address] with { Value = _held[tag.Address].Value is short held ? held : _held[tag.Address].Value })];
        }
    }

    private sealed class Heard
    {
        private readonly List<(object? Value, TransactionError? Unreadable, bool Initial)> _calls = [];

        public IReadOnlyList<(object? Value, TransactionError? Unreadable, bool Initial)> Calls
        {
            get
            {
                lock (_calls)
                {
                    return [.. _calls];
                }
            }
        }

        // How many values each call carried.
        public List<int> Together { get; } = [];

        public void Handler(IReadOnlyList<WatchedValue> heard, bool isFirst)
        {
            lock (_calls)
            {
                Together.Add(heard.Count);
                _calls.AddRange(heard.Select(value => (value.Value, value.Unreadable, isFirst)));
            }
        }
    }
}
