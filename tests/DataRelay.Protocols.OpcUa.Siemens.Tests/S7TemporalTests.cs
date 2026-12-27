using DataRelay.Controllers.Siemens;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Programs;
using Opc.Ua;
using Xunit;

namespace DataRelay.Protocols.OpcUa.Siemens.Tests;

// How the dates of an S7-1500 cross the OPC UA border. The byte patterns are
// the ones the bench's server sent and kept.
public sealed class S7TemporalTests
{
    private const string What = "'At'";

    private static readonly ExpandedNodeId DtlEncoding = new("TE_DTL", 0, SiemensNodes.Namespace, 0);

    private static ExtensionObject Dtl(string hex) => new(DtlEncoding, ByteString.FromHexString(hex));

    // Each pair is a moment and the form the server holds it in, weekday
    // included, Sunday being 1: the first day of 1990 is a Monday (2), of
    // 1970 a Thursday (5), the last day of 2089 a Saturday (7), of 2554 a
    // Tuesday (3).
    public static TheoryData<PlcType, object, DateTime> Exact => new()
    {
        { SiemensTypes.Date, (ushort)0, new DateTime(1990, 1, 1) },
        { SiemensTypes.Date, (ushort)13000, new DateTime(2025, 8, 5) },
        { SiemensTypes.Date, (ushort)65378, new DateTime(2168, 12, 31) },
        { SiemensTypes.DateAndTime, "9001010000000002", new DateTime(1990, 1, 1) },
        { SiemensTypes.DateAndTime, "2610301234567896", new DateTime(2026, 10, 30, 12, 34, 56, 789) },
        { SiemensTypes.DateAndTime, "8912312359599997", new DateTime(2089, 12, 31, 23, 59, 59, 999) },
        { SiemensTypes.Dtl, "B20701010500000000000000", new DateTime(1970, 1, 1) },
        { SiemensTypes.Dtl, "EA070A1E060C2238BCCC5B07", new DateTime(2026, 10, 30, 12, 34, 56).AddTicks(1_234_567) },
        { SiemensTypes.Dtl, "FA090C1F03173B3B9CC99A3B", new DateTime(2555, 1, 1).AddTicks(-1) },
    };

    // A moment the type holds exactly reads as itself and is written back
    // to the same bytes, weekday computed from the date, at both ends of each
    // range and in between; a slip in the BCD, the byte order or the epoch
    // would hand the PLC a different day without any error.
    [Theory]
    [MemberData(nameof(Exact))]
    public void AMomentTheTypeHolds_CrossesBothWaysUnchanged(PlcType type, object raw, DateTime moment)
    {
        object server = Server(type, raw);

        Assert.Equal(moment, S7Temporal.FromServer(server, type, What));
        Assert.Equal(Comparable(server), Comparable(S7Temporal.ToServer(moment, type, What)));
    }

    // A DTL is written as the TE_DTL structure of the Siemens namespace,
    // the only form the server takes for it.
    [Fact]
    public void ADtl_IsWrittenAsTheSiemensStructure()
    {
        var written = Assert.IsType<ExtensionObject>(S7Temporal.ToServer(new DateTime(1970, 1, 1), SiemensTypes.Dtl, What));

        Assert.Equal(DtlEncoding, written.TypeId);
        Assert.Equal(ExtensionObjectEncoding.Binary, written.Encoding);
    }

    // What the type cannot hold of a DateTime is dropped, never rounded up:
    // a DATE_AND_TIME keeps the milliseconds (.7899999 becomes .789), a DTL
    // read keeps steps of 100 ns (123456789 ns becomes 1234567 ticks).
    // Rounding up could carry into the next second, or the next year.
    [Fact]
    public void WhatTheTypeCannotHold_IsDropped()
    {
        DateTime fine = new DateTime(2026, 10, 30, 12, 34, 56).AddTicks(7_899_999);

        Assert.Equal("2610301234567896", Convert.ToHexString((byte[])S7Temporal.ToServer(fine, SiemensTypes.DateAndTime, What)));
        Assert.Equal(
            new DateTime(2026, 10, 30, 12, 34, 56).AddTicks(1_234_567),
            S7Temporal.FromServer(Dtl("EA070A1E060C223815CD5B07"), SiemensTypes.Dtl, What));
    }

    // The weekday read back is not checked: it follows from the date, and a
    // PLC program that sets the date alone leaves it stale. Tried with 0, a
    // wrong day and the right one on the same DATE_AND_TIME and DTL.
    [Theory]
    [InlineData("DateAndTime", "2610301234560000")]
    [InlineData("DateAndTime", "2610301234560003")]
    [InlineData("DateAndTime", "2610301234560006")]
    [InlineData("Dtl", "EA070A1E000C223800000000")]
    [InlineData("Dtl", "EA070A1E020C223800000000")]
    [InlineData("Dtl", "EA070A1E060C223800000000")]
    public void TheWeekdayRead_IsNotChecked(string typeName, string raw)
    {
        PlcType type = SiemensTypes.Named(typeName)!;

        Assert.Equal(new DateTime(2026, 10, 30, 12, 34, 56), S7Temporal.FromServer(Server(type, raw), type, What));
    }

    // The server keeps whatever it is sent, so the PLC can hold a value that
    // is no moment: each one stops the run with ValueNotConvertible rather
    // than reaching SQL Server as some other date. Tried with a 13th month,
    // a BCD digit A in the year and in the milliseconds, 25 o'clock, a
    // DATE_AND_TIME of 7 bytes, a 30th of February, a DTL of year 0 and of
    // year 10000, which no DateTime holds, a month 30, a full second of
    // nanoseconds, a DTL whose body is not its 12 bytes, and a value of the
    // wrong kind.
    [Theory]
    [InlineData("Date", 0)]
    [InlineData("DateAndTime", "2613011234567896")]
    [InlineData("DateAndTime", "2A10301234567896")]
    [InlineData("DateAndTime", "261030123456A896")]
    [InlineData("DateAndTime", "2610301234567A96")]
    [InlineData("DateAndTime", "2610302534567896")]
    [InlineData("DateAndTime", "26103012345678")]
    [InlineData("Dtl", "EA07021E010C223800000000")]
    [InlineData("Dtl", "000001010100000000000000")]
    [InlineData("Dtl", "102701010100000000000000")]
    [InlineData("Dtl", "EA071E0A060C223815CD5B07")]
    [InlineData("Dtl", "EA070A1E060C223800CA9A3B")]
    [InlineData("Dtl", "EA070A1E060C2238")]
    public void AValueThatIsNoMoment_StopsTheRun(string typeName, object raw)
    {
        PlcType type = SiemensTypes.Named(typeName)!;

        TransactionException ex = Assert.Throws<TransactionException>(() => S7Temporal.FromServer(Server(type, raw), type, What));

        Assert.Equal(ErrorCode.ValueNotConvertible, ex.Error.Code);
    }

    // What the server gave in place of a moment is told by its start alone.
    // Tried with a million bytes and a text of a million characters. Risk: a
    // server that decides how long a line of the logs, of the page and of the
    // answer to the PLC is.
    [Fact]
    public void ALongValueThatIsNoMoment_IsToldByItsStart()
    {
        Assert.All(
            new object[] { new byte[1_000_000], new string('a', 1_000_000) },
            value => Assert.InRange(Assert.Throws<TransactionException>(() => S7Temporal.FromServer(value, SiemensTypes.Dtl, What)).Error.Detail.Length, 1, 200));
    }

    // A moment the encoding cannot carry is refused before anything is
    // written, a step past each end: a DATE counts the days from 1990-01-01
    // in a UInt16, a DATE_AND_TIME names its year by two digits, 1990 to
    // 2089. Written anyway, the PLC would keep another date than the one
    // sent. A DTL carries the year of any DateTime, so it has no such end.
    [Theory]
    [MemberData(nameof(NotCarried))]
    public void AMomentTheEncodingCannotCarry_IsRefused(PlcType type, DateTime moment)
    {
        TransactionException ex = Assert.Throws<TransactionException>(() => S7Temporal.ToServer(moment, type, What));

        Assert.Equal(ErrorCode.ValueNotConvertible, ex.Error.Code);
    }

    public static TheoryData<PlcType, DateTime> NotCarried => new()
    {
        { SiemensTypes.Date, new DateTime(1989, 12, 31) },
        { SiemensTypes.Date, new DateTime(1990, 1, 1).AddDays(ushort.MaxValue + 1) },
        { SiemensTypes.DateAndTime, new DateTime(1990, 1, 1).AddTicks(-1) },
        { SiemensTypes.DateAndTime, new DateTime(2090, 1, 1) },
    };

    // Which moments a type admits is the controller's to say, and the engine
    // checks them when a value read becomes a datum and before one is
    // written: the dialect carries a moment its encoding holds whatever the
    // type's range, both ways, and the engine refuses it. Tried with a DATE
    // of the last day a UInt16 counts and a DTL in 1969 and in 2555. Risk: a
    // range kept in two places that drift apart, or a value the encoding
    // holds lost because only the dialect judged it.
    [Theory]
    [MemberData(nameof(OutsideTheType))]
    public void AMomentOutsideTheTypesRange_IsCarried_AndTheEngineRefusesIt(PlcType type, DateTime moment)
    {
        object server = S7Temporal.ToServer(moment, type, What);

        Assert.Equal(moment, S7Temporal.FromServer(server, type, What));
        TransactionException ex = Assert.Throws<TransactionException>(() => PlcConvert.ToPlc(moment, type, null, What));
        Assert.Equal(ErrorCode.ValueNotConvertible, ex.Error.Code);
    }

    public static TheoryData<PlcType, DateTime> OutsideTheType => new()
    {
        { SiemensTypes.Date, new DateTime(1990, 1, 1).AddDays(ushort.MaxValue) },
        { SiemensTypes.Dtl, new DateTime(1969, 12, 31, 23, 59, 59) },
        { SiemensTypes.Dtl, new DateTime(2555, 1, 1) },
    };

    // Only a DateTime becomes a date on the PLC: anything else is refused,
    // never guessed at.
    [Theory]
    [InlineData("Date")]
    [InlineData("DateAndTime")]
    [InlineData("Dtl")]
    public void ANonMoment_IsRefusedForADateTag(string typeName)
    {
        PlcType type = SiemensTypes.Named(typeName)!;

        TransactionException ex = Assert.Throws<TransactionException>(() => S7Temporal.ToServer("2026-10-30", type, What));

        Assert.Equal(ErrorCode.ValueNotConvertible, ex.Error.Code);
    }

    // Every other type crosses this class as it is, both ways: the dates
    // are the only values it carries in a form of their own (the characters
    // go through S7Characters). Tried
    // with an Int, a TIME_OF_DAY, a TIME and a Byte.
    [Theory]
    [InlineData("Int", (short)-5)]
    [InlineData("TimeOfDay", 37_815_250u)]
    [InlineData("Time", 90_000)]
    [InlineData("Byte", (byte)7)]
    public void OtherTypes_PassThrough(string typeName, object value)
    {
        PlcType type = SiemensTypes.Named(typeName)!;

        Assert.Same(value, S7Temporal.FromServer(value, type, What));
        Assert.Same(value, S7Temporal.ToServer(value, type, What));
    }

    // A raw value as the server sends it: a DATE's UInt16 as given, a
    // DATE_AND_TIME's bytes and a DTL's body from their hex.
    private static object Server(PlcType type, object raw) => (type.Name, raw) switch
    {
        (nameof(SiemensTypes.Dtl), string hex) => Dtl(hex),
        (_, string hex) => Convert.FromHexString(hex),
        _ => raw
    };

    private static object Comparable(object server) => server switch
    {
        byte[] bytes => Convert.ToHexString(bytes),
        ExtensionObject structure when structure.TryGetAsBinary(out ByteString body) => body.ToHexString(),
        _ => server
    };
}
