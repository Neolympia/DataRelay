using System.Buffers.Binary;
using DataRelay.Controllers.Siemens;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Pieces;
using Opc.Ua;

namespace DataRelay.Protocols.OpcUa.Siemens;

// How an S7-1500's OPC UA server carries its dates, seen on a 1516 V4.0 on
// the test bench, and the DateTime a transaction holds instead:
// - DATE: a UInt16, the days since 1990-01-01;
// - DATE_AND_TIME: 8 bytes of BCD, the year's last two digits (90-99 the
//   1990s, 00-89 the 2000s), month, day, hour, minute, second, then the
//   milliseconds in three digits and the weekday in the last half-byte;
// - DTL: a TE_DTL structure of 12 bytes, a little-endian UInt16 year, month,
//   day, weekday, hour, minute, second and a little-endian UInt32 of
//   nanoseconds.
// The server stores whatever it is sent, a 13th month or a wrong weekday
// included, so what arrives and is no moment stops the run with
// ValueNotConvertible. The weekday read back is not checked: it follows from
// the date, and a PLC program that writes the date alone leaves it stale.
// Which moments a type admits is the controller's to say (SiemensTypes), and
// the engine checks them both ways; here only what the encoding cannot carry
// is refused: a DATE before its epoch or past the days a UInt16 counts, a
// DATE_AND_TIME outside the century its two digits of year name, a DTL
// whose year no DateTime holds. None of this is yet confirmed on a
// controller rather than a simulator.
// A DateTime counts in steps of 100 ns, like SQL Server's datetime2: a DTL's
// nanoseconds below that are dropped on the way in, and anything finer than
// a millisecond on the way into a DATE_AND_TIME.
internal static class S7Temporal
{
    private static readonly DateTime Epoch = new(1990, 1, 1);

    private static readonly DateTime EndOfDateAndTime = new(2090, 1, 1);

    private const int DtlLength = 12;
    private const uint NanosecondsPerSecond = 1_000_000_000;
    private const uint NanosecondsPerTick = 100;

    private static readonly ExpandedNodeId DtlEncoding = new("TE_DTL", 0, SiemensNodes.Namespace, 0);

    public static bool Carries(PlcType type) =>
        S7Values.Is(type, SiemensTypes.Date) || S7Values.Is(type, SiemensTypes.DateAndTime) || S7Values.Is(type, SiemensTypes.Dtl);

    // A value just read, as a transaction holds it; every other type passes
    // through as the server gave it.
    public static object? FromServer(object? value, PlcType type, string what)
    {
        if (S7Values.Is(type, SiemensTypes.Date))
        {
            return value is ushort days ? Epoch.AddDays(days) : throw NotAMoment(value, type, what);
        }

        if (S7Values.Is(type, SiemensTypes.DateAndTime))
        {
            return value is byte[] { Length: S7Values.DateAndTimeLength } bytes && DateAndTime(bytes) is { } moment
                ? moment
                : throw NotAMoment(value, type, what);
        }

        if (S7Values.Is(type, SiemensTypes.Dtl))
        {
            return value is ExtensionObject structure && structure.TryGetAsBinary(out ByteString body) && Dtl(body.Span) is { } moment
                ? moment
                : throw NotAMoment(value, type, what);
        }

        return value;
    }

    // A value about to be written, in the form the server takes; every other
    // type passes through. PlcConvert has already made it a DateTime.
    public static object ToServer(object value, PlcType type, string what)
    {
        if (!Carries(type))
        {
            return value;
        }

        if (value is not DateTime moment)
        {
            throw S7Values.NotFitting($"{what} holds {Describe(value)}, which is no {type}.");
        }

        if (S7Values.Is(type, SiemensTypes.Date))
        {
            return moment >= Epoch && (moment.Date - Epoch).Days <= ushort.MaxValue
                ? (ushort)(moment.Date - Epoch).Days
                : throw NotCarried(moment, type, what);
        }

        if (S7Values.Is(type, SiemensTypes.DateAndTime))
        {
            return moment >= Epoch && moment < EndOfDateAndTime
                ? DateAndTime(moment)
                : throw NotCarried(moment, type, what);
        }

        return new ExtensionObject(DtlEncoding, ByteString.From(Dtl(moment)));
    }

    private static DateTime? DateAndTime(byte[] bytes)
    {
        int?[] digits = [.. bytes.Take(6).Select(Bcd)];
        int? hundreds = Digit(bytes[6] >> 4);
        int? tens = Digit(bytes[6] & 0x0F);
        int? units = Digit(bytes[7] >> 4);
        if (digits.Any(digit => digit is null) || hundreds is null || tens is null || units is null)
        {
            return null;
        }

        int year = digits[0]!.Value < 90 ? 2000 + digits[0]!.Value : 1900 + digits[0]!.Value;
        return Moment(year, digits[1]!.Value, digits[2]!.Value, digits[3]!.Value, digits[4]!.Value, digits[5]!.Value)
            ?.AddMilliseconds((hundreds.Value * 100) + (tens.Value * 10) + units.Value);
    }

    private static byte[] DateAndTime(DateTime moment)
    {
        int milliseconds = moment.Millisecond;
        return
        [
            ToBcd(moment.Year % 100),
            ToBcd(moment.Month),
            ToBcd(moment.Day),
            ToBcd(moment.Hour),
            ToBcd(moment.Minute),
            ToBcd(moment.Second),
            ToBcd(milliseconds / 10),
            (byte)(((milliseconds % 10) << 4) | Weekday(moment))
        ];
    }

    private static DateTime? Dtl(ReadOnlySpan<byte> body)
    {
        if (body.Length != DtlLength)
        {
            return null;
        }

        ushort year = BinaryPrimitives.ReadUInt16LittleEndian(body);
        uint nanoseconds = BinaryPrimitives.ReadUInt32LittleEndian(body[8..]);
        if (year < DateTime.MinValue.Year || year > DateTime.MaxValue.Year || nanoseconds >= NanosecondsPerSecond)
        {
            return null;
        }

        return Moment(year, body[2], body[3], body[5], body[6], body[7])?.AddTicks(nanoseconds / NanosecondsPerTick);
    }

    private static byte[] Dtl(DateTime moment)
    {
        var body = new byte[DtlLength];
        BinaryPrimitives.WriteUInt16LittleEndian(body, (ushort)moment.Year);
        body[2] = (byte)moment.Month;
        body[3] = (byte)moment.Day;
        body[4] = Weekday(moment);
        body[5] = (byte)moment.Hour;
        body[6] = (byte)moment.Minute;
        body[7] = (byte)moment.Second;
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(8), (uint)(moment.Ticks % TimeSpan.TicksPerSecond) * NanosecondsPerTick);
        return body;
    }

    // The fields as the PLC holds them, or null when they name no moment.
    private static DateTime? Moment(int year, int month, int day, int hour, int minute, int second)
    {
        if (month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month) || hour > 23 || minute > 59 || second > 59)
        {
            return null;
        }

        return new DateTime(year, month, day, hour, minute, second);
    }

    // Sunday is 1 on the PLC, Saturday 7.
    private static byte Weekday(DateTime moment) => (byte)((int)moment.DayOfWeek + 1);

    private static int? Bcd(byte value) => Digit(value >> 4) * 10 + Digit(value & 0x0F);

    private static int? Digit(int nibble) => nibble <= 9 ? nibble : null;

    private static byte ToBcd(int value) => (byte)(((value / 10) << 4) | (value % 10));

    private static TransactionException NotAMoment(object? value, PlcType type, string what) =>
        S7Values.NotFitting($"{what} holds {Describe(value)}, which is no {type}.");

    private static TransactionException NotCarried(DateTime moment, PlcType type, string what) =>
        S7Values.NotFitting($"{what} gets {moment:yyyy-MM-ddTHH:mm:ss.FFFFFFF}, which no {type} carries.");

    private static string Describe(object? value) => value switch
    {
        null => "nothing",
        byte[] bytes => ForeignText.Abridged(Convert.ToHexString(bytes)),
        ExtensionObject structure when structure.TryGetAsBinary(out ByteString body) => ForeignText.Abridged(body.ToHexString()),
        _ => $"{ForeignText.Abridged($"{value}")} ({value.GetType().Name})"
    };
}
