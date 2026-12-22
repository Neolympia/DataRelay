using System.Globalization;
using System.Numerics;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Programs;

// Moves a value from one type to another during a run: a datum into a
// tag or a variable, a procedure's output into a datum; into a parameter it
// is the parameter's type that moves it. The parser has already made sure
// the kinds fit; what is left is the value itself, which must fit the
// narrower type too and be one the type admits. Nothing is cut short or
// rounded quietly: a value that does not fit stops the run with
// ValueNotConvertible, and the PLC hears why. The one rounding is into a
// single or a double, which are approximate by nature: a number there
// becomes the nearest one the type holds. NaN and the infinities are no
// number a tag means, in either. What lies below a type's step is dropped
// instead, never rounded: a moment's time of day going into a date, and a
// fraction of a millisecond going into a time of day.
public static class PlcConvert
{
    public static object ToPlc(object? value, PlcType type, int? maxLength, string what)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(what);

        if (value is null or DBNull)
        {
            throw NotFitting($"{what} is null; a PLC tag cannot hold that.");
        }

        object? converted;
        try
        {
            converted = type.Form switch
            {
                ValueForm.Bit => value is bool flag ? flag : Whole(value) is { } bit && (bit.IsZero || bit.IsOne) ? bit.IsOne : null,
                ValueForm.Int8 => (sbyte?)Whole(value),
                ValueForm.UInt8 => (byte?)Whole(value),
                ValueForm.Int16 => (short?)Whole(value),
                ValueForm.UInt16 => (ushort?)Whole(value),
                ValueForm.Int32 => (int?)Whole(value),
                ValueForm.UInt32 => (uint?)Whole(value),
                ValueForm.Int64 => (long?)Whole(value),
                ValueForm.UInt64 => (ulong?)Whole(value),
                ValueForm.Single => Single(value) is { } single && float.IsFinite(single) ? single : null,
                ValueForm.Double => Real(value) is { } real && double.IsFinite(real) ? real : null,
                ValueForm.Decimal => Exact(value),
                ValueForm.Character => value switch { char letter => letter, string { Length: 1 } text => text[0], _ => null },
                ValueForm.Text => Text(value) is { } text && (maxLength is null || text.Length <= maxLength) ? text : null,
                ValueForm.Date => Moment(value)?.Date,
                ValueForm.Moment => Moment(value),
                ValueForm.MomentWithOffset => value is DateTimeOffset offset ? offset : null,
                ValueForm.TimeOfDay => TimeOfDay(value is TimeSpan time ? time.Ticks / TimeSpan.TicksPerMillisecond : (decimal?)Whole(value)),
                ValueForm.Duration => (int?)Whole(value),
                _ => null
            };
        }
        catch (Exception ex) when (ex is OverflowException or InvalidCastException or FormatException)
        {
            throw NotFitting($"{what} holds {Shown(value)}, which does not fit a {type}.", ex);
        }

        if (converted is null)
        {
            throw NotFitting($"{what} holds {Shown(value)} ({value.GetType().Name}), which does not fit a {type}.");
        }

        return type.Admits(converted) ? converted : throw NotAdmitted(what, converted, type);
    }

    // A value of a shape that may be an array: each element as ToPlc carries
    // one, into an array of the CLR type the PLC type is held in. Into a tag
    // an array takes exactly its elements, the ones its index range writes; a
    // datum takes at most as many. An array already of that CLR type, of a
    // type whose every value fits, is handed on without a copy.
    public static object ToPlc(object? value, DatumShape shape, string what, bool intoTag)
    {
        ArgumentNullException.ThrowIfNull(what);

        if (shape.Elements is not { } elements)
        {
            return ToPlc(value, shape.Type, shape.MaxLength, what);
        }

        if (value is not Array array || array.Rank != 1)
        {
            throw NotFitting($"{what} holds {(value is null ? "null" : Shown(value))}, which is no array of {shape.Type}.");
        }

        if (intoTag ? array.Length != elements : array.Length > elements)
        {
            throw NotFitting(intoTag
                ? $"{what} holds {array.Length} elements; the tag takes exactly {elements}."
                : $"{what} holds {array.Length} elements; it takes at most {elements}.");
        }

        Type element = shape.Type.HeldIn;
        if (array.GetType().GetElementType() == element && EveryValueFits(shape.Type))
        {
            return array;
        }

        var converted = Array.CreateInstance(element, array.Length);
        for (int i = 0; i < array.Length; i++)
        {
            converted.SetValue(ToPlc(array.GetValue(i), shape.Type, shape.MaxLength, $"{what}[{i}]"), i);
        }

        return converted;
    }

    // A datum on its way to a database: in its form's CLR type, but a time of
    // day, which counts milliseconds in a number and would read as one, as
    // the TimeSpan it is. A duration goes as the milliseconds it counts:
    // a database's time is a time of day, which holds no negative duration
    // and none of a day or more.
    public static object? ForDatabase(object? value, PlcType type)
    {
        ArgumentNullException.ThrowIfNull(type);

        return type.Form == ValueForm.TimeOfDay && value is uint milliseconds ? TimeSpan.FromMilliseconds(milliseconds) : value;
    }

    // A long text is cut in a message, which goes to the PLC and the log.
    private const int LongestShown = 80;

    // A long text is cut in a message, which goes to the PLC and the log,
    // never inside a character of two UTF-16 units.
    internal static string Abridged(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (text.Length <= LongestShown)
        {
            return text;
        }

        int cut = char.IsHighSurrogate(text[LongestShown - 1]) ? LongestShown - 1 : LongestShown;
        return $"{text[..cut]}...";
    }

    // Written the same whatever language the computer speaks: the PLC and the
    // log are read elsewhere too.
    private static string? Shown(object value) => value switch
    {
        string text => Abridged(text),
        DateTime moment => Shown(moment),
        IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString()
    };

    private static string Shown(DateTime moment) => moment.ToString("yyyy-MM-ddTHH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture);

    // A value the type admits, coming from wherever: one of the type's CLR
    // type that it does not admit stops the run as one of another type
    // would. A text is named by its first character the type does not hold.
    internal static TransactionException NotAdmitted(string what, object value, PlcType type)
    {
        string shown = value switch
        {
            char letter => Character(letter),
            string text when text.FirstOrDefault(letter => letter > type.LastCharacter) is var refused && refused != default => $"a text with {Character(refused)}",
            DateTime moment => Shown(moment),
            _ => $"'{Shown(value)}'"
        };

        return NotFitting($"{what} holds {shown}, which a {type} cannot hold.");
    }

    // A value a procedure parameter does not hold, the parameter named as
    // the database's own messages write it.
    internal static TransactionException NotTaken(string what, object value, string shownParameter)
    {
        string shown = value switch
        {
            string text => $"a text of {text.Length} characters",
            byte[] bytes => $"{bytes.Length} bytes",
            DateTime moment => Shown(moment),
            _ => $"'{Shown(value)}'"
        };

        return NotFitting($"{what} holds {shown}, which {shownParameter} cannot take.");
    }

    private static string Character(char letter) => $"'{letter}' (U+{(int)letter:X4})";

    // A CLR value of the type's own CLR type is always one the type holds,
    // except a real number that is no number, a time of day past midnight,
    // a text longer than the tag, and a character, a text or a moment the
    // type does not admit.
    private static bool EveryValueFits(PlcType type) =>
        type.Family == ValueFamily.WholeNumber
        || type.Form is ValueForm.Bit or ValueForm.Duration
        || (type.Form == ValueForm.Character && type.LastCharacter == char.MaxValue);

    // An integral value, from whatever number it arrived as; a number with a
    // fraction is not one, and a bit is 0 or 1. BigInteger holds every one
    // exactly: a float or a double through decimal would keep only 7 or 15
    // significant digits and round the rest away.
    private static BigInteger? Whole(object value)
    {
        return value switch
        {
            bool flag => flag ? BigInteger.One : BigInteger.Zero,
            float single => float.IsFinite(single) && single == MathF.Truncate(single) ? new BigInteger(single) : null,
            double real => double.IsFinite(real) && real == Math.Truncate(real) ? new BigInteger(real) : null,
            decimal number => number == decimal.Truncate(number) ? new BigInteger(number) : null,
            ulong large => new BigInteger(large),
            sbyte or byte or short or ushort or int or uint or long => new BigInteger(Convert.ToInt64(value, CultureInfo.InvariantCulture)),
            _ => null
        };
    }

    // A whole number past 2^24 (single) or 2^53 (double) has no exact form in
    // the type and arrives as its nearest neighbour, as 0.1 does. Each is
    // rounded once, from the type it came in: a long rounded first to a double
    // and then to a float can miss the nearest float, and so can a decimal,
    // whose own conversions go through a double; its text parses correctly
    // rounded.
    private static float? Single(object value)
    {
        return value switch
        {
            bool flag => flag ? 1 : 0,
            sbyte number => number,
            byte number => number,
            short number => number,
            ushort number => number,
            int number => number,
            uint number => number,
            long number => number,
            ulong number => number,
            decimal number => float.Parse(number.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture),
            float number => number,
            double number => (float)number,
            _ => null
        };
    }

    private static double? Real(object value)
    {
        return value switch
        {
            bool flag => flag ? 1 : 0,
            decimal number => double.Parse(number.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture),
            sbyte or byte or short or ushort or int or uint or long or ulong or float or double => Convert.ToDouble(value, CultureInfo.InvariantCulture),
            _ => null
        };
    }

    // A number in decimal digits, which only a decimal or a whole number is
    // exactly: a float or a double would be rounded to fit, and is refused.
    private static decimal? Exact(object value)
    {
        return value switch
        {
            bool flag => flag ? 1 : 0,
            decimal number => number,
            sbyte or byte or short or ushort or int or uint or long or ulong => Convert.ToDecimal(value, CultureInfo.InvariantCulture),
            _ => null
        };
    }

    // A time of day counts the milliseconds since midnight, so it runs from 0
    // to one short of a day; anything else is no time of day at all. What
    // lies below a millisecond is dropped, never rounded, as a moment's
    // below its type's step: a database's time finer than a millisecond
    // would otherwise fail every time it reaches a tag.
    internal static uint? TimeOfDay(decimal? milliseconds) =>
        milliseconds is >= 0 and < DayMilliseconds.Last + 1m ? (uint)milliseconds : null;

    private static string? Text(object value) => value switch { string text => text, char letter => letter.ToString(), _ => null };

    private static DateTime? Moment(object value) => value as DateTime?;

    private static TransactionException NotFitting(string detail, Exception? inner = null) =>
        new(new TransactionError(ErrorCode.ValueNotConvertible, detail), inner);
}
