using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using DataRelay.Contracts;
using DataRelay.Controllers.Siemens;
using DataRelay.Databases.SqlServer;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Observability;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Programs;
using DataRelay.Engine.Runtime;
using DataRelay.Protocols.OpcUa;
using DataRelay.Protocols.OpcUa.Siemens;
using Microsoft.Extensions.Logging.Abstractions;
using Opc.Ua;
using Opc.Ua.Client;
using Opc.Ua.Security.Certificates;
using Xunit;

namespace DataRelay.Engine.SmokeTests;

// The engine's own OPC UA client, SignAndEncrypt and strict certificate
// trust included, driving the real ProgramRunner against an S7-1500.
// Only the database is faked. This is the first test in which DataRelay's
// code, rather than the SDK's, talks to a PLC.
[Collection(EchoBlockTurns.Name)]
public sealed class OpcUaEngineIntegrationTest(S7PlcFixture plc) : IClassFixture<S7PlcFixture>, IDisposable
{
    private readonly SemaphoreSlim _executeGate = new(1);

    // Both waits end as soon as what they wait for is there, so a generous
    // ceiling costs nothing when the test passes.
    private static readonly TimeSpan AnswerWait = TimeSpan.FromSeconds(30);

    // The test bench answers a close at once but takes seconds to drop a
    // session that held subscriptions, about nine with fifty; not yet
    // confirmed on a controller. The ceiling stays under the session timeout,
    // after which a session left open would go by itself and pass for closed.
    private static readonly TimeSpan SessionCloseWait = TimeSpan.FromSeconds(20);

    // Longer than the ten seconds the subscription lives uncollected, and the
    // interval it is next looked at.
    private static readonly TimeSpan SubscriptionLossWait = TimeSpan.FromSeconds(15);

    private static readonly PlcTag Trigger = BenchTags.Tag(BenchTags.BatchTrigger, SiemensTypes.Int);
    private static readonly PlcTag Input = BenchTags.Tag(BenchTags.BatchInput, SiemensTypes.DInt);
    private static readonly PlcTag Output = BenchTags.Tag(BenchTags.BatchOutput, SiemensTypes.DInt);
    private static readonly PlcTag Done = BenchTags.Tag(BenchTags.BatchDone, SiemensTypes.Bool);
    private static readonly PlcTag Error = BenchTags.Tag(BenchTags.BatchError, SiemensTypes.Bool);
    private static readonly PlcTag Code = BenchTags.Tag(BenchTags.BatchErrorCode, SiemensTypes.DInt);
    private static readonly PlcTag Message = BenchTags.Tag(BenchTags.BatchErrorMessage, SiemensTypes.String, 64);

    private static readonly NodeId[] OperationLimits =
    [
        VariableIds.Server_ServerCapabilities_OperationLimits_MaxNodesPerRead,
        VariableIds.Server_ServerCapabilities_OperationLimits_MaxNodesPerWrite
    ];

    // Over a signed and encrypted session, a run reads its inputs, calls
    // the procedure, writes the result and answers success: no error, code 0,
    // an empty message, and the trigger reset. It proves the engine's own OPC
    // UA code works against a real server, not only against the in-memory
    // fake.
    [Fact]
    public async Task Engine_RunsATransactionEndToEndOverSignAndEncrypt()
    {
        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IPlcSession session = await plc.ConnectAsync(Station(), ct);
        await session.WriteAsync([Write(Input, 21)], ct);

        await RunOnceAsync(session, new DoublingExecutor(), ct);

        IReadOnlyList<object?> values = await session.ReadAsync([Error, Code, Message, Output, Trigger], ct);

        Assert.True(values[0] is false, $"Run failed with code {values[1]}: {values[2]}");
        Assert.Equal(0, values[1]);
        Assert.Equal(string.Empty, values[2]);
        Assert.Equal(42, values[3]);
        Assert.Equal((short)0, values[4]);
    }

    // A station may mix transactions read by overclock with subscribed ones
    // over one session: each starts from its own condition, the overclocked
    // one at 10 ms read by the session's reader and the other by the
    // subscription, and answers. A reader that took the subscription's place
    // for the whole session, or the other way round, would leave one of them
    // deaf, and one that subscribed to both would pass for working; the log
    // says which way each start went. Tried with Batch overclocked and Echo
    // subscribed, both raised.
    [Fact]
    public async Task Session_AMixedStation_StartsTheOverclockedAndTheSubscribed()
    {
        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;
        Station station = Station(overclock: 10, echo: true);
        var log = new RecordingLogger();
        using var loggers = new OneLoggerFactory(log);
        await using IPlcSession session = await plc.ConnectAsync(station, ct, loggers);
        await using var batch = new ProgramRunner(station.Transactions[0], session, Context(new DoublingExecutor()), station.Timeouts.Write);
        await using var echo = new ProgramRunner(station.Transactions[1], session, Context(new DoublingExecutor()), station.Timeouts.Write);
        PlcTag echoTrigger = BenchTags.Tag(BenchTags.EchoTrigger, SiemensTypes.Int);
        PlcTag echoDone = BenchTags.Tag(BenchTags.EchoDone, SiemensTypes.Bool);
        await session.WriteAsync([Write(Trigger, (short)0), Write(echoTrigger, (short)0), Write(echoDone, false), Write(Input, 21)], ct);
        await ClearAnswerAsync(session, ct);
        await batch.ArmAsync(ct);
        await echo.ArmAsync(ct);
        await Task.Delay(300, ct);

        await session.WriteAsync([Write(Trigger, (short)1), Write(echoTrigger, (short)1)], ct);
        await WaitForAnswerAsync(session, ct);

        DateTime deadline = DateTime.UtcNow + AnswerWait;
        IReadOnlyList<object?> echoed = await session.ReadAsync([echoDone, echoTrigger], ct);
        while (echoed is not [true, (short)0] && DateTime.UtcNow < deadline)
        {
            await Task.Delay(50, ct);
            echoed = await session.ReadAsync([echoDone, echoTrigger], ct);
        }

        Assert.Equal([true, (short)0], echoed);
        Assert.Equal(42, Assert.Single(await session.ReadAsync([Output], ct)));

        // 2109: a reader made for an interval; 2103: a start sampled by the
        // subscription.
        Assert.Equal(1, log.Events.Count(id => id == 2109));
        Assert.Equal(1, log.Events.Count(id => id == 2103));
    }

    // When the procedure fails, the PLC is told so through its answer tags:
    // Done stays false, Error is raised, and the code and message are those
    // of the failure. The PLC program has no other way to learn that its
    // request was not carried out.
    [Fact]
    public async Task Engine_ReportsAProcedureFailureThroughTheAnswer()
    {
        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IPlcSession session = await plc.ConnectAsync(Station(), ct);
        var failure = new TransactionError(ErrorCode.ProcedureFailed, "Deadlock victim");
        await RunOnceAsync(session, new DoublingExecutor(failure), ct);

        IReadOnlyList<object?> values = await session.ReadAsync([Done, Error, Code, Message], ct);

        Assert.Equal(false, values[0]);
        Assert.Equal(true, values[1]);
        Assert.Equal((int)ErrorCode.ProcedureFailed, values[2]);
        Assert.Equal(
            "E20001 The stored procedure reported an error. Deadlock victim",
            Assert.IsType<string>(values[3]));
    }

    // A block may read or write thousands of tags; the PLC takes only so many
    // per request, and says how many in its OperationLimits. More than that,
    // in a single read and a single write, must still go through whole and in
    // order: 2000 Int of distinct values against the limits the PLC reports.
    [Fact]
    public async Task Session_MoreTagsThanThePlcTakesPerRequest_StillGoThrough()
    {
        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IPlcSession session = await plc.ConnectAsync(Station(), ct);

        // A station names only its PLC's tags, so the server's own limits are
        // read in a session of their own.
        OpcUaClient client = await plc.CreateTrustingClientAsync(ct);
        await using (BrowseSession server = await client.OpenBrowseAsync(Station().Plc, ct))
        {
            foreach (NodeId limit in OperationLimits)
            {
                Assert.True((await server.Session.ReadValueAsync(limit, ct)).WrappedValue.TryGetValue(out uint most));
                Assert.InRange(most, 1u, (uint)BenchTags.BatchManyLength - 1);
            }
        }

        PlcTag[] tags = [.. Enumerable.Range(0, BenchTags.BatchManyLength).Select(i => BenchTags.Tag(BenchTags.BatchMany(i), SiemensTypes.Int))];
        object?[] written = [.. Enumerable.Range(0, BenchTags.BatchManyLength).Select(i => (object?)(short)(1000 - i))];

        await session.WriteAsync([.. tags.Select((tag, i) => Write(tag, written[i]!))], ct);
        IReadOnlyList<object?> values = await session.ReadAsync(tags, ct);

        Assert.Equal(written, values);
    }

    // A tag the PLC does not have stops a read with PlcReadFailed and a
    // write with PlcWriteFailed, each naming the tag as the station writes
    // it, without the namespace the station leaves out; and the tags beside
    // it are read and written as before, in the same session, when asked
    // without it. An integrator finds a mistyped address by that name alone,
    // the PLC's ErrorMessage has no room for the prefix, and one mistake must
    // not cost the rest of a block.
    // Tried with one missing member of "Batch" between two that exist,
    // twice over, since the session keeps what it learned at the first use.
    [Fact]
    public async Task Session_ATagThePlcDoesNotHave_IsNamedAsTheStationWritesIt()
    {
        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IPlcSession session = await plc.ConnectAsync(Station(), ct);
        const string address = "Batch.NoSuchMember";
        PlcTag missing = BenchTags.Tag(address, SiemensTypes.DInt);
        PlcTag[] withMissing = [Input, missing, Output];

        for (int attempt = 0; attempt < 2; attempt++)
        {
            TransactionException read = await Assert.ThrowsAsync<TransactionException>(() => session.ReadAsync(withMissing, ct));
            Assert.Equal(ErrorCode.PlcReadFailed, read.Error.Code);
            Assert.Contains(address, read.Error.Detail, StringComparison.Ordinal);
            Assert.DoesNotContain("nsu=", read.Error.Detail, StringComparison.Ordinal);

            TransactionException write = await Assert.ThrowsAsync<TransactionException>(
                () => session.WriteAsync([Write(Input, 7), Write(missing, 8), Write(Output, 9)], ct));
            Assert.Equal(ErrorCode.PlcWriteFailed, write.Error.Code);
            Assert.Contains(address, write.Error.Detail, StringComparison.Ordinal);
            Assert.DoesNotContain("nsu=", write.Error.Detail, StringComparison.Ordinal);

            await session.WriteAsync([Write(Input, 11 + attempt), Write(Output, 21 + attempt)], ct);
            Assert.Equal([11 + attempt, 21 + attempt], await session.ReadAsync([Input, Output], ct));
        }
    }

    // A start condition on a tag the PLC does not have is refused when it is
    // armed, with PlcWatchFailed and the tag's name, subscribed and
    // overclocked alike. Risk: a mistyped address read for ever as a tag
    // without a value, the station Connected, no run ever started and nothing
    // that says why.
    [Theory]
    [InlineData(null)]
    [InlineData(5)]
    public async Task Session_WatchingATagThePlcDoesNotHave_IsRefused(int? overclock)
    {
        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IPlcSession session = await plc.ConnectAsync(Station(), ct);
        const string address = "Batch.NoSuchMember";

        TransactionException refused = await Assert.ThrowsAsync<TransactionException>(
            () => session.WatchAsync([BenchTags.Tag(address, SiemensTypes.DInt)], overclock, (_, _) => { }, ct));

        Assert.Equal(ErrorCode.PlcWatchFailed, refused.Error.Code);
        Assert.Contains(address, refused.Error.Detail, StringComparison.Ordinal);
    }

    // A write the PLC refuses on a tag it has names that tag as the station
    // writes it, although the session by then addresses it with an id the
    // server handed out, which would tell an integrator nothing. Tried with
    // a text written to a DInt, after a first write that made the session
    // learn the tag.
    [Fact]
    public async Task Session_AWriteThePlcRefuses_NamesTheTagAsTheStationWritesIt()
    {
        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IPlcSession session = await plc.ConnectAsync(Station(), ct);
        await session.WriteAsync([Write(Input, 1)], ct);

        TransactionException refused = await Assert.ThrowsAsync<TransactionException>(
            () => session.WriteAsync([Write(Input, "not a number")], ct));

        Assert.Equal(ErrorCode.PlcWriteFailed, refused.Error.Code);
        Assert.Contains(BenchTags.BatchInput, refused.Error.Detail, StringComparison.Ordinal);
    }

    // The PLC's three dates, written through the engine's session, come
    // back as the same moment and are stored with the weekday of their
    // date (Sunday 1): at both ends of each range and at a moment with a
    // fraction of a second, a millisecond for a DATE_AND_TIME, 100 ns for a
    // DTL. The server stores whatever it is sent, so a wrong encoding would
    // show only as a wrong date on the PLC.
    [Theory]
    [MemberData(nameof(Moments))]
    public async Task Session_ADate_ComesBackAsTheSameMoment(PlcType type, DateTime moment, string stored)
    {
        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IPlcSession session = await plc.ConnectAsync(Station(), ct);
        PlcTag tag = BenchTags.Tag(BenchTags.TypesMember(type), type);

        await session.WriteAsync([Write(tag, moment)], ct);

        Assert.Equal(moment, Assert.Single(await session.ReadAsync([tag], ct)));
        Assert.Equal(stored, Raw(Assert.Single(await session.ReadAsync([AsServerHoldsIt(tag)], ct))));
    }

    public static TheoryData<PlcType, DateTime, string> Moments => new()
    {
        { SiemensTypes.Date, new DateTime(1990, 1, 1), "0" },
        { SiemensTypes.Date, new DateTime(2026, 10, 30), "13451" },
        { SiemensTypes.Date, new DateTime(2168, 12, 31), "65378" },
        { SiemensTypes.DateAndTime, new DateTime(1990, 1, 1), "9001010000000002" },
        { SiemensTypes.DateAndTime, new DateTime(2026, 10, 30, 12, 34, 56, 789), "2610301234567896" },
        { SiemensTypes.DateAndTime, new DateTime(2089, 12, 31, 23, 59, 59, 999), "8912312359599997" },
        { SiemensTypes.Dtl, new DateTime(1970, 1, 1), "B20701010500000000000000" },
        { SiemensTypes.Dtl, new DateTime(2026, 10, 30, 12, 34, 56).AddTicks(1_234_567), "EA070A1E060C2238BCCC5B07" },
        { SiemensTypes.Dtl, new DateTime(2555, 1, 1).AddTicks(-1), "FA090C1F03173B3B9CC99A3B" },
    };

    // The PLC can hold a date that is no moment, since its server stores
    // whatever it is sent: reading one stops the run with
    // ValueNotConvertible instead of handing SQL Server some other date.
    // Tried with a DATE_AND_TIME of month 13 and a DTL of 30 February; a
    // DATE has no such value, every count of days being a moment.
    [Theory]
    [InlineData("DateAndTime", "2613011234567896")]
    [InlineData("Dtl", "EA07021E010C223800000000")]
    public async Task Session_ADateThatIsNoMoment_IsNotRead(string typeName, string stored)
    {
        PlcType type = SiemensTypes.Named(typeName)!;

        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IPlcSession session = await plc.ConnectAsync(Station(), ct);
        PlcTag tag = BenchTags.Tag(BenchTags.TypesMember(type), type);

        await session.WriteAsync([Write(AsServerHoldsIt(tag), AsServerHolds(type, stored))], ct);

        TransactionException ex = await Assert.ThrowsAsync<TransactionException>(() => session.ReadAsync([tag], ct));
        Assert.Equal(ErrorCode.ValueNotConvertible, ex.Error.Code);
    }

    // A subscription hands on a date as a read does: the moment the PLC
    // holds, first as the baseline, then at each change; and a date that is
    // no moment arrives as ValueNotConvertible with no value. Delivered as
    // the server holds it, a DATE_AND_TIME would be a new array at every
    // notification and a change event could never tell two equal dates, and
    // an overclock would hear a change at every read. Tried with each of the
    // three types, then a DATE past 2168, which still counts a moment and
    // arrives as it, a DATE_AND_TIME of month 13 and a DTL of 30 February,
    // subscribed and read every 10 ms.
    [Theory]
    [InlineData("Date", "65535", "2169-06-06", null)]
    [InlineData("DateAndTime", "2613011234567896", null, null)]
    [InlineData("Dtl", "EA07021E010C223800000000", null, null)]
    [InlineData("Date", "65535", "2169-06-06", 10)]
    [InlineData("DateAndTime", "2613011234567896", null, 10)]
    [InlineData("Dtl", "EA07021E010C223800000000", null, 10)]
    public async Task Session_ADateSubscribedTo_ArrivesAsAMoment(string typeName, string stored, string? moment, int? overclock)
    {
        PlcType type = SiemensTypes.Named(typeName)!;

        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IPlcSession session = await plc.ConnectAsync(Station(), ct);
        PlcTag tag = BenchTags.Tag(BenchTags.TypesMember(type), type);
        var first = new DateTime(2026, 10, 31);
        var second = new DateTime(2026, 11, 1);
        await session.WriteAsync([Write(tag, first)], ct);

        var notifications = System.Threading.Channels.Channel.CreateUnbounded<(object? Value, TransactionError? Unreadable)>();
        await using IAsyncDisposable subscription = await session.WatchAsync(
            [tag], overclock, (heard, _) => notifications.Writer.TryWrite((heard[0].Value, heard[0].Unreadable)), ct);

        Assert.Equal((first, (TransactionError?)null), await NextAsync(notifications.Reader, ct));

        await session.WriteAsync([Write(tag, second)], ct);
        Assert.Equal((second, (TransactionError?)null), await NextAsync(notifications.Reader, ct));

        await session.WriteAsync([Write(AsServerHoldsIt(tag), AsServerHolds(type, stored))], ct);
        (object? value, TransactionError? error) = await NextAsync(notifications.Reader, ct);
        if (moment is null)
        {
            Assert.Null(value);
            Assert.Equal(ErrorCode.ValueNotConvertible, error?.Code);
        }
        else
        {
            Assert.Equal((DateTime.Parse(moment, CultureInfo.InvariantCulture), (TransactionError?)null), (value, error));
        }
    }

    // A DATE past the last day its type holds, 2168-12-31, is read as the
    // moment its days count, and the engine stops the run with
    // ValueNotConvertible when it becomes a datum: which moments a type
    // admits is the controller's to say, never the dialect's. Tried with the
    // last day a UInt16 counts. Risk: a date the PLC's own instructions
    // misread handed to SQL Server, or a range kept in two places.
    [Fact]
    public async Task Session_ADatePastItsType_IsReadAsItsMoment_AndTheEngineRefusesIt()
    {
        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IPlcSession session = await plc.ConnectAsync(Station(), ct);
        PlcTag tag = BenchTags.Tag(BenchTags.TypesMember(SiemensTypes.Date), SiemensTypes.Date);

        await session.WriteAsync([Write(AsServerHoldsIt(tag), AsServerHolds(SiemensTypes.Date, "65535"))], ct);

        object? read = Assert.Single(await session.ReadAsync([tag], ct));
        Assert.Equal(new DateTime(2169, 6, 6), read);
        TransactionException ex = Assert.Throws<TransactionException>(() => PlcConvert.ToPlc(read, DatumShape.Of(tag), "'Day'", intoTag: false));
        Assert.Equal(ErrorCode.ValueNotConvertible, ex.Error.Code);
    }

    // A tag with Elements is read and written as one node, the elements from
    // Start counted from the array's first whatever its lower bound on the
    // PLC, for every type DataRelay knows; a range that counted from the
    // declared bound would move every value by one without an error. Tried
    // on an Array[1..10] of each type: the whole array written and read back,
    // four elements from Start 3 read and then written while the others stay,
    // and one element from Start 9 (the last, a single index).
    [Theory]
    [MemberData(nameof(EveryType))]
    public async Task Session_AnArray_IsReadAndWrittenFromItsStart(PlcType type)
    {
        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IPlcSession session = await plc.ConnectAsync(Station(), ct);
        int? maxLength = type.TakesLength ? BenchTags.ArraysTextLength : null;
        PlcTag whole = BenchTags.Tag(BenchTags.ArraysMember(type), type, maxLength) with { Elements = BenchTags.ArraysLength };
        PlcTag middle = whole with { Elements = 4, Start = 3 };
        PlcTag last = whole with { Elements = 1, Start = 9 };
        object?[] first = [.. Enumerable.Range(0, BenchTags.ArraysLength).Select(i => ArraySample(type, i))];
        object?[] second = [.. Enumerable.Range(10, 4).Select(i => ArraySample(type, i))];

        await session.WriteAsync([Write(whole, ToTag(first, whole))], ct);
        Assert.Equal(Items(ToTag(first, whole)), Items(Assert.Single(await session.ReadAsync([whole], ct))));
        Assert.Equal(Items(ToTag(first[3..7], middle)), Items(Assert.Single(await session.ReadAsync([middle], ct))));
        Assert.Equal(Items(ToTag(first[9..], last)), Items(Assert.Single(await session.ReadAsync([last], ct))));

        await session.WriteAsync([Write(middle, ToTag(second, middle))], ct);
        object?[] expected = [.. first[..3], .. second, .. first[7..]];
        Assert.Equal(Items(ToTag(expected, whole)), Items(Assert.Single(await session.ReadAsync([whole], ct))));
    }

    // An array larger than one request is read and written in slices, each a
    // range of its own counted from the tag's Start, and joined again in the
    // order of its elements, for every type DataRelay knows; a slice put in
    // another's place, or an element taken twice, shows only on a real
    // server's ranges. Tried on an Array[1..10] of each type under a limit of
    // three elements a request: the whole array (slices of 3, 3, 3 and 1, the
    // last beside an INT of the same list) written and read back, then four
    // elements from Start 3 (3 and 1) written and the whole read again.
    [Theory]
    [MemberData(nameof(EveryType))]
    public async Task Session_AnArrayLargerThanARequest_IsReadAndWrittenInSlices(PlcType type)
    {
        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;
        int? maxLength = type.TakesLength ? BenchTags.ArraysTextLength : null;
        PlcTag whole = BenchTags.Tag(BenchTags.ArraysMember(type), type, maxLength) with { Elements = BenchTags.ArraysLength };
        PlcTag middle = whole with { Elements = 4, Start = 3 };
        PlcTag beside = BenchTags.Tag(BenchTags.TypesMember(SiemensTypes.Int), SiemensTypes.Int);
        OpcUaClient client = await plc.CreateTrustingClientAsync(ct);
        await using OpcUaPlcSession session = await client.OpenAsync(
            Station().Plc,
            $"DataRelay:slices:{Guid.NewGuid():N}",
            (opened, token) => OpcUaPlcSession.CreateAsync(opened, SiemensDialect.Instance, client.Telemetry, NullLogger.Instance, (int)RequestSizes.Bytes(whole with { Elements = 3 }), token),
            ct);
        object?[] first = [.. Enumerable.Range(0, BenchTags.ArraysLength).Select(i => ArraySample(type, i))];
        object?[] second = [.. Enumerable.Range(10, 4).Select(i => ArraySample(type, i))];

        await session.WriteAsync([Write(whole, ToTag(first, whole)), Write(beside, (short)-1234)], ct);
        IReadOnlyList<object?> read = await session.ReadAsync([whole, beside], ct);
        Assert.Equal(Items(ToTag(first, whole)), Items(read[0]));
        Assert.Equal((short)-1234, read[1]);

        await session.WriteAsync([Write(middle, ToTag(second, middle))], ct);
        object?[] expected = [.. first[..3], .. second, .. first[7..]];
        Assert.Equal(Items(ToTag(expected, whole)), Items(Assert.Single(await session.ReadAsync([whole], ct))));
    }

    public static TheoryData<PlcType> EveryType => [.. SiemensTypes.Instance.All];

    // A read or a write its token cuts short while the server is at work
    // ends as a cancellation, which the block's timeout turns into its own
    // code, never as the PLC refusing it (PlcReadFailed, PlcWriteFailed):
    // the SDK reports the cut as BadRequestInterrupted, and an integrator
    // told the PLC failed would look for the fault in the wrong place. Tried
    // with the 2000 INTs of Batch.Many, two requests' worth of nodes,
    // registered by a first read and write. A second read and write each
    // measure their request, and the token falls at half that time; the
    // cancellation must carry the server's interrupted request inside, so
    // a token that fell before anything was sent does not pass for it.
    [Fact]
    public async Task Session_ARequestCutShortByItsToken_IsACancellation()
    {
        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;
        PlcTag[] many = [.. Enumerable.Range(0, BenchTags.BatchManyLength).Select(i => BenchTags.Tag(BenchTags.BatchMany(i), SiemensTypes.Int))];
        PlcValueWrite[] writes = [.. many.Select(tag => Write(tag, (short)7))];
        OpcUaClient client = await plc.CreateTrustingClientAsync(ct);
        await using OpcUaPlcSession session = await client.OpenAsync(
            Station().Plc,
            $"DataRelay:cut:{Guid.NewGuid():N}",
            (opened, token) => OpcUaPlcSession.CreateAsync(opened, SiemensDialect.Instance, client.Telemetry, NullLogger.Instance, token),
            ct);
        await session.ReadAsync(many, ct);
        await session.WriteAsync(writes, ct);

        TimeSpan reading = await HalfOf(() => session.ReadAsync(many, ct));
        OperationCanceledException read = await CutAsync(reading, token => session.ReadAsync(many, token));
        Assert.IsType<ServiceResultException>(read.InnerException);

        TimeSpan writing = await HalfOf(() => session.WriteAsync(writes, ct));
        OperationCanceledException written = await CutAsync(writing, token => session.WriteAsync(writes, token));
        Assert.IsType<ServiceResultException>(written.InnerException);

        async Task<OperationCanceledException> CutAsync(TimeSpan after, Func<CancellationToken, Task> request)
        {
            using var cut = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cut.CancelAfter(after);
            return await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request(cut.Token));
        }
    }

    // Half the time a request takes, at least a millisecond.
    private static async Task<TimeSpan> HalfOf(Func<Task> request)
    {
        long started = Stopwatch.GetTimestamp();
        await request();
        TimeSpan half = Stopwatch.GetElapsedTime(started) / 2;
        return half < TimeSpan.FromMilliseconds(1) ? TimeSpan.FromMilliseconds(1) : half;
    }

    // A character written to a CHAR or a WCHAR comes back as the same
    // character, and a CHAR holds its Latin-1 number on the PLC. The server
    // carries a CHAR as a Byte and a WCHAR as a UInt16 and refuses a .NET
    // char, so without the conversion no character tag could be written at
    // all. Tried with 'a', 'é' (233 on the PLC) and 'ÿ' for CHAR, 'α' for
    // WCHAR.
    [Theory]
    [InlineData("Char", 'a', (byte)97)]
    [InlineData("Char", 'é', (byte)233)]
    [InlineData("Char", 'ÿ', (byte)255)]
    [InlineData("WChar", 'α', (ushort)0x3B1)]
    public async Task Session_ACharacter_ComesBackTheSame(string typeName, char letter, object stored)
    {
        PlcType type = SiemensTypes.Named(typeName)!;

        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IPlcSession session = await plc.ConnectAsync(Station(), ct);
        PlcTag tag = BenchTags.Tag(BenchTags.TypesMember(type), type);

        await session.WriteAsync([Write(tag, letter)], ct);

        Assert.Equal(letter, Assert.Single(await session.ReadAsync([tag], ct)));
        Assert.Equal(stored, Assert.Single(await session.ReadAsync([AsServerHoldsIt(tag)], ct)));
    }

    // The i-th value of an array of the type, each different from its
    // neighbours where the type allows it.
    private static object ArraySample(PlcType type, int i) => type.Name switch
    {
        nameof(SiemensTypes.Bool) => i % 3 == 0,
        nameof(SiemensTypes.Char) => (char)('a' + i),
        nameof(SiemensTypes.WChar) => (char)('α' + i),
        nameof(SiemensTypes.String) => $"s{i}",
        nameof(SiemensTypes.WString) => $"ω{i}",
        nameof(SiemensTypes.Date) => new DateTime(2026, 1, 1).AddDays(i),
        nameof(SiemensTypes.DateAndTime) => new DateTime(2026, 1, 1, 12, 34, 56, 789).AddDays(i),
        nameof(SiemensTypes.Dtl) => new DateTime(2026, 1, 1, 12, 34, 56).AddTicks(1_234_567).AddDays(i),
        nameof(SiemensTypes.TimeOfDay) or nameof(SiemensTypes.Time) => (i + 1) * 1000,
        _ => i + 1
    };

    private static object ToTag(object?[] values, PlcTag tag) => PlcConvert.ToPlc(values, DatumShape.Of(tag), "sample", intoTag: true);

    private static object?[] Items(object? array) => [.. Assert.IsAssignableFrom<Array>(array).Cast<object?>()];

    private static async Task<(object? Value, TransactionError? Unreadable)> NextAsync(
        System.Threading.Channels.ChannelReader<(object? Value, TransactionError? Unreadable)> reader, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(AnswerWait);
        return await reader.ReadAsync(timeout.Token);
    }

    private static readonly ExpandedNodeId DtlEncoding = new("TE_DTL", 0, SiemensNodes.Namespace, 0);

    // A date in the form the server holds it, from the text Raw shows.
    private static object AsServerHolds(PlcType type, string stored) => type.Name switch
    {
        nameof(SiemensTypes.Date) => ushort.Parse(stored, CultureInfo.InvariantCulture),
        nameof(SiemensTypes.Dtl) => new ExtensionObject(DtlEncoding, ByteString.FromHexString(stored)),
        _ => Convert.FromHexString(stored)
    };

    // The same variable under a type the session passes through untouched,
    // to see or set the form the server holds, as a PLC program would.
    private static PlcTag AsServerHoldsIt(PlcTag tag) => tag with { Type = SiemensTypes.Int };

    private static string Raw(object? value) => value switch
    {
        byte[] bytes => Convert.ToHexString(bytes),
        ExtensionObject structure when structure.TryGetAsBinary(out ByteString body) => body.ToHexString(),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture)!
    };

    // A PLC address nobody can resolve is a connection failure like any
    // other, handed to the station to retry, never an exception that takes
    // the process down with it.
    [Fact]
    public async Task Client_UnresolvableHost_IsAConnectionFailureNotACrash()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        OpcUaClient client = await plc.CreateClientAsync(trustServer: false, ct);
        Station unreachable = Station("opc.tcp://plc.invalid:4840/");

        // DNS failure surfaces from the SDK as a bare SocketException; the
        // boundary must still hand the station a TransactionException.
        TransactionException ex = await Assert.ThrowsAsync<TransactionException>(
            () => client.ConnectAsync(unreachable.Plc, SiemensDialect.Instance, ct));

        Assert.Equal(ErrorCode.PlcConnectFailed, ex.Error.Code);
    }

    // A PLC certificate nobody has trusted is never accepted on its own: the
    // connection is refused, and the certificate is waiting in rejected/ for
    // an operator to inspect and trust.
    [Fact]
    public async Task Client_RefusesAServerNobodyHasTrustedYet()
    {
        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;
        OpcUaClient client = await plc.CreateClientAsync(trustServer: false, ct);
        // The stack keeps no rejected certificate of its own here, so only
        // the engine's own parking can put one in the store: what is checked
        // is that, not a race the stack may happen to win.
        Assert.IsType<CertificateManager>(client.Configuration.CertificateManager).MaxRejectedCertificates = -1;

        TransactionException ex = await Assert.ThrowsAsync<TransactionException>(
            () => client.ConnectAsync(Station().Plc, SiemensDialect.Instance, ct));

        Assert.Equal(ErrorCode.PlcConnectFailed, ex.Error.Code);

        // The refused certificate is in rejected/ for an operator to inspect
        // and promote - the whole point of the segregation - by the time the
        // refusal is reported, with no wait: the stack's own save runs in the
        // background and gives up when its lock is busy for five seconds,
        // which on a loaded machine left the store empty.
        ITelemetryContext telemetry = DefaultTelemetry.Create(_ => { });
        using ICertificateStore rejected = client.Rejected.OpenStore(telemetry);
        using CertificateCollection parked = await rejected.EnumerateAsync(ct);
        Assert.Contains(parked, certificate => certificate.Thumbprint == plc.Certificate.Thumbprint);
    }

    // Trusting a refused PLC from the studio lets the station connect, and
    // the station is named on the certificate; taking trust away ends the
    // open session at once rather than when the link happens to drop, says
    // so as the reason, so the station's status does not read as a broken
    // link, and the next attempt is refused again.
    [Fact]
    public async Task Certificate_TrustedThenDistrusted_ConnectsThenEndsTheSession()
    {
        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;
        using OpcUaClient client = await plc.CreateClientAsync(trustServer: false, ct);
        using var stores = new PlcCertificateStores(client, NullLogger<PlcCertificateStores>.Instance);
        await Assert.ThrowsAsync<TransactionException>(() => client.ConnectAsync(Station().Plc, SiemensDialect.Instance, ct));

        PlcCertificate refused = Assert.Single(await stores.ListAsync(ct), certificate => certificate.Thumbprint == plc.Certificate.Thumbprint);
        Assert.Equal(["Bench"], refused.Stations);
        Assert.True(await stores.TrustAsync(refused.Thumbprint, ct));
        await using IPlcSession session = await client.ConnectAsync(Station().Plc, SiemensDialect.Instance, ct);

        Assert.True(await stores.DistrustAsync(refused.Thumbprint, ct));

        Assert.Equal("The PLC's certificate is no longer trusted.", await session.SessionLost.WaitAsync(TimeSpan.FromSeconds(5), ct));
        await Assert.ThrowsAsync<TransactionException>(() => client.ConnectAsync(Station().Plc, SiemensDialect.Instance, ct));
    }

    // A session whose subscription the PLC no longer keeps ends, saying why,
    // so the station connects again; one that merely has nothing to report
    // stays up. Risk: after a link silent for longer than the subscription's
    // lifetime but shorter than the session's, reads and keep-alives succeed,
    // the station shows Connected, and no start is ever heard again.
    [Fact]
    public async Task Session_SubscriptionDroppedByThePlc_EndsAndSaysWhy()
    {
        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;
        OpcUaClient client = await plc.CreateTrustingClientAsync(ct);
        ISession? opened = null;
        await using OpcUaPlcSession session = await client.OpenAsync(
            Station().Plc,
            $"DataRelay:dropped:{Guid.NewGuid():N}",
            (raw, token) =>
            {
                opened = raw;
                return OpcUaPlcSession.CreateAsync(raw, SiemensDialect.Instance, client.Telemetry, NullLogger.Instance, token);
            },
            ct);

        // Past the lifetime of the subscription, with no start condition
        // changing: the server's own keep-alives are enough.
        await Task.Delay(SubscriptionLossWait, ct);
        Assert.False(session.SessionLost.IsCompleted);

        // As the server does by itself, so the SDK is not told.
        Subscription subscription = Assert.Single(opened!.Subscriptions);
        await opened.DeleteSubscriptionsAsync(null, new[] { subscription.Id }.ToArrayOf(), ct);

        Assert.Equal("The PLC stopped reporting the start conditions.", await session.SessionLost.WaitAsync(SubscriptionLossWait, ct));
    }

    // A connection that fails once its session is open closes that session on
    // the PLC, attempt after attempt: a station retrying every few seconds
    // would otherwise use up the few sessions an S7-1500 has, which its HMI
    // and SCADA need too. The refusal is the PLC's own: it takes a limited
    // number of subscriptions per session and none overall that a test could
    // reach, so the session is filled first and the engine's subscription is
    // the one too many. The session is seen in the PLC's list during each
    // attempt, so its absence afterwards is not a list that never shows it.
    [Fact]
    public async Task Client_SubscriptionRefusedByThePlc_LeavesNoSessionOnIt()
    {
        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;
        OpcUaClient client = await plc.CreateTrustingClientAsync(ct);
        PlcLink link = Station().Plc;
        await using BrowseSession observer = await client.OpenBrowseAsync(link, ct);
        string name = $"DataRelay:refused:{Guid.NewGuid():N}";

        for (int attempt = 0; attempt < 3; attempt++)
        {
            bool listedWhileOpen = false;

            TransactionException ex = await Assert.ThrowsAsync<TransactionException>(() => client.OpenAsync(
                link,
                name,
                async (session, token) =>
                {
                    listedWhileOpen = (await SessionNamesAsync(observer.Session, token)).Contains(name);
                    await UseUpSubscriptionsAsync(session, client.Telemetry, token);
                    return await OpcUaPlcSession.CreateAsync(session, SiemensDialect.Instance, client.Telemetry, NullLogger.Instance, token);
                },
                ct));

            Assert.Equal(ErrorCode.PlcConnectFailed, ex.Error.Code);
            Assert.Contains(nameof(StatusCodes.BadTooManySubscriptions), ex.Error.Detail, StringComparison.Ordinal);
            Assert.True(listedWhileOpen);
            Assert.True(await LeavesTheListAsync(observer.Session, name, ct), $"Session still on the PLC after {SessionCloseWait}.");
        }
    }

    private static async Task<bool> LeavesTheListAsync(ISession observer, string name, CancellationToken ct)
    {
        var waited = Stopwatch.StartNew();
        while ((await SessionNamesAsync(observer, ct)).Contains(name))
        {
            if (waited.Elapsed > SessionCloseWait)
            {
                return false;
            }

            await Task.Delay(100, ct);
        }

        return true;
    }

    private static async Task<IReadOnlyList<string>> SessionNamesAsync(ISession session, CancellationToken ct)
    {
        DataValue list = await session.ReadValueAsync(VariableIds.Server_ServerDiagnostics_SessionsDiagnosticsSummary_SessionDiagnosticsArray, ct);
        Assert.True(list.WrappedValue.TryGetStructure(out ArrayOf<SessionDiagnosticsDataType> sessions));
        return [.. sessions.ConvertAll(each => each.SessionName!)];
    }

    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The session owns its subscriptions and ends them when it closes.")]
    private static async Task UseUpSubscriptionsAsync(ISession session, ITelemetryContext telemetry, CancellationToken ct)
    {
        while (true)
        {
            var subscription = new Subscription(telemetry, new SubscriptionOptions { PublishingInterval = 1000, PublishingEnabled = true, KeepAliveCount = 10, LifetimeCount = 100 });
            session.AddSubscription(subscription);
            try
            {
                await subscription.CreateAsync(ct);
            }
            catch (ServiceResultException refused) when (refused.StatusCode == StatusCodes.BadTooManySubscriptions)
            {
                await session.RemoveSubscriptionAsync(subscription, ct);
                return;
            }
        }
    }

    // With echo, a second transaction answers on the Echo block, started by
    // its own trigger and always subscribed to.
    private Station Station(string? endpointUrl = null, int? overclock = null, bool echo = false)
    {
        TransactionConfig echoes = new(
            "Echo",
            new ConditionConfig(Compare: new CompareConfig(new TagConfig(BenchTags.EchoTrigger, "Int"), ComparisonOperator.Equal, "1")),
            [],
            [],
            new EndConfig(
                Done: new TagConfig(BenchTags.EchoDone, "Bool"),
                Reset: [new ResetConfig(BenchTags.EchoTrigger, "Int", Value: "0")]));

        var config = new StationConfig(
            "Bench",
            SiemensController.Instance.Name,
            new Dictionary<string, JsonElement> { [OpcUaLinkConfig.Section] = StationConfigJson.Section(new OpcUaLinkConfig(endpointUrl ?? plc.EndpointUrl, OpcUaSecurityPolicy.Basic256Sha256)) },
            new DatabaseConfig("Db") { Sections = new() { [SqlServerLinkConfig.Section] = StationConfigJson.Section(new SqlServerLinkConfig()) } },
            new PhaseTimeoutsConfig(ReadMs: 2_000, ExecuteMs: 2_000, WriteMs: 2_000),
            [
                new TransactionConfig(
                    "Batch",
                    new ConditionConfig(Compare: new CompareConfig(new TagConfig(BenchTags.BatchTrigger, "Int"), ComparisonOperator.Equal, "1")),
                    [],
                    [
                        new StepConfig(Read: new ReadStepConfig(null, [new ReadTagConfig("In", BenchTags.BatchInput, "DInt")])),
                        new StepConfig(Execute: new ExecuteStepConfig("dbo.Batch", [new ProcedureInputConfig("In", "int", "In")], [new ProcedureOutputConfig("Out", "int", "Out")])),
                        new StepConfig(Write: new WriteStepConfig(null, [new WriteTagConfig(BenchTags.BatchOutput, "DInt", From: "Out")]))
                    ],
                    new EndConfig(
                        Done: new TagConfig(BenchTags.BatchDone, "Bool"),
                        Error: new TagConfig(BenchTags.BatchError, "Bool"),
                        ErrorCode: new TagConfig(BenchTags.BatchErrorCode, "DInt"),
                        ErrorMessage: new TagConfig(BenchTags.BatchErrorMessage, "String", 64),
                        Reset: [new ResetConfig(BenchTags.BatchTrigger, "Int", Value: "0")]),
                    overclock),
                .. echo ? [echoes] : Array.Empty<TransactionConfig>()
            ]);

        return ValidStation.From(config);
    }

    // One run as the PLC program drives it: the transaction armed, the
    // previous answer cleared, the trigger raised, the answer awaited.
    private async Task RunOnceAsync(IPlcSession session, IProcedureExecutor executor, CancellationToken ct)
    {
        await using ProgramRunner runner = await ArmAsync(session, executor, ct);
        await ClearAnswerAsync(session, ct);
        await session.WriteAsync([Write(Trigger, (short)1)], ct);
        await WaitForAnswerAsync(session, ct);
    }

    // The subscription's first publish carries the initial snapshot; a trigger
    // written before it lands would be baked into the baseline and never fire.
    private async Task<ProgramRunner> ArmAsync(IPlcSession session, IProcedureExecutor executor, CancellationToken ct)
    {
        Station station = Station();
        var runner = new ProgramRunner(station.Transactions[0], session, Context(executor), station.Timeouts.Write);
        await runner.ArmAsync(ct);
        await Task.Delay(300, ct);
        return runner;
    }

    // What a PLC program does before raising a trigger: clear the previous
    // answer, so the flags that come up next are this run's and not the
    // last one's.
    private static Task ClearAnswerAsync(IPlcSession session, CancellationToken ct)
    {
        return session.WriteAsync(
            [Write(Done, false), Write(Error, false), Write(Code, 0), Write(Message, string.Empty)],
            ct);
    }

    // The answer is one write of several tags, and a read made meanwhile may
    // see some of them before the others, on this server as on a real one:
    // it is complete once the trigger's reset has landed too.
    private static async Task WaitForAnswerAsync(IPlcSession session, CancellationToken ct)
    {
        DateTime deadline = DateTime.UtcNow + AnswerWait;
        while (DateTime.UtcNow < deadline)
        {
            IReadOnlyList<object?> flags = await session.ReadAsync([Done, Error, Trigger], ct);
            if ((flags[0] is true || flags[1] is true) && flags[2] is (short)0)
            {
                return;
            }

            await Task.Delay(50, ct);
        }

        Assert.Fail($"No answer within {AnswerWait}.");
    }

    // A start condition that already holds when its transaction is armed
    // starts nothing, subscribed or overclocked: the PLC's server hands over
    // the current value first, and only the condition's next rise starts a
    // run, exactly one. Risk: a restart of DataRelay serving again a request
    // the PLC made before it, with the values of then.
    [Theory]
    [InlineData(null)]
    [InlineData(5)]
    public async Task Arming_ATriggerAlreadyHigh_StartsOnlyItsNextRise(int? overclock)
    {
        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IPlcSession session = await plc.ConnectAsync(Station(), ct);
        await session.WriteAsync([Write(Trigger, (short)1)], ct);
        await ClearAnswerAsync(session, ct);
        Station station = Station(overclock: overclock);
        await using var runner = new ProgramRunner(station.Transactions[0], session, Context(new DoublingExecutor()), station.Timeouts.Write);
        await runner.ArmAsync(ct);
        await Task.Delay(3000, ct);
        IReadOnlyList<object?> armed = await session.ReadAsync([Done, Trigger], ct);
        Assert.False(armed[0] is true, "a run started on the value the trigger had when armed");
        Assert.Equal((short)1, armed[1]);

        await session.WriteAsync([Write(Trigger, (short)0)], ct);
        await Task.Delay(500, ct);
        await session.WriteAsync([Write(Trigger, (short)1)], ct);
        await WaitForAnswerAsync(session, ct);
        await ClearAnswerAsync(session, ct);
        await Task.Delay(3000, ct);
        Assert.False((await session.ReadAsync([Done], ct))[0] is true, "a second run started");
    }

    public void Dispose() => _executeGate.Dispose();

    private RunnerContext Context(IProcedureExecutor executor)
    {
        return new RunnerContext(executor, _executeGate, NullStationObserver.Instance, NullLogger.Instance);
    }

    private static PlcValueWrite Write(PlcTag tag, object value) => new(tag, value);

    private sealed class DoublingExecutor(TransactionError? failure = null) : IProcedureExecutor
    {
        public Task<IReadOnlyList<object?>> CallAsync(ProcedureCall request, CancellationToken ct)
        {
            if (failure is not null)
            {
                throw new TransactionException(failure);
            }

            return Task.FromResult<IReadOnlyList<object?>>([Convert.ToInt64(request.Inputs[0].Value, CultureInfo.InvariantCulture) * 2]);
        }
    }
}
