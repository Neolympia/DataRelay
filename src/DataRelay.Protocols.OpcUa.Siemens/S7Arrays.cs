using System.Globalization;
using DataRelay.Controllers.Siemens;
using DataRelay.Engine.Pieces;
using Opc.Ua;

namespace DataRelay.Protocols.OpcUa.Siemens;

// A tag that is an array, read and written as one node: the index range of
// its elements, and each element carried as S7Values carries one value.
// The range counts from the array's first element whatever its lower bound
// on the PLC, as OPC UA numbers the elements of a value. An S7-1500's server
// carries an array of DATE_AND_TIME as a matrix of bytes, one row of eight
// per element, so its range names the rows and every byte of each; every
// other array is a plain one (a 1518 V3.1 on the test bench).
internal static class S7Arrays
{
    // An OPC UA numeric range: one index alone, or the first and the last.
    public static string? Range(PlcTag tag)
    {
        ArgumentNullException.ThrowIfNull(tag);

        string? elements = tag.Elements switch
        {
            null => null,
            1 => tag.Start.ToString(CultureInfo.InvariantCulture),
            int count => string.Create(CultureInfo.InvariantCulture, $"{tag.Start}:{tag.Start + count - 1}")
        };
        return elements is not null && S7Values.Is(tag.Type, SiemensTypes.DateAndTime)
            ? string.Create(CultureInfo.InvariantCulture, $"{elements},0:{S7Values.DateAndTimeLength - 1}")
            : elements;
    }

    // A value just read. An array the server gives with other than the
    // elements asked for is no value of the tag: it is never shortened or
    // padded quietly. First is where a slice of a longer tag begins, so an
    // error names the element as the tag counts it.
    public static object? FromServer(Variant read, PlcTag tag, string what, int first)
    {
        ArgumentNullException.ThrowIfNull(tag);

        // A transaction holds .NET's own arrays, which is what the stack calls
        // its legacy form; bytes come as an array of Byte or as one
        // ByteString, which OPC UA holds for the same.
        object? value = read.TryGetValue(out ByteString bytes) ? bytes.ToArray() : read.AsBoxedObject(Variant.BoxingBehavior.Legacy);

        if (tag.Elements is not { } elements)
        {
            return S7Values.FromServer(value, tag.Type, what);
        }

        Array? array = S7Values.Is(tag.Type, SiemensTypes.DateAndTime) ? Rows(value) : value as Array;
        if (array is null || array.Rank != 1 || array.Length != elements)
        {
            throw S7Values.NotFitting($"{what} gave {Describe(value)} where {elements} elements of {tag.Type} were asked for.");
        }

        if (!S7Values.Converted(tag.Type))
        {
            return array;
        }

        var converted = Array.CreateInstance(tag.Type.HeldIn, elements);
        for (int i = 0; i < elements; i++)
        {
            converted.SetValue(S7Values.FromServer(array.GetValue(i), tag.Type, $"{what}[{first + i}]"), i);
        }

        return converted;
    }

    // A value about to be written, which PlcConvert has made an array of the
    // tag's CLR type with exactly its elements.
    public static Variant ToServer(object value, PlcTag tag, string what, int first = 0)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(tag);

        if (tag.Elements is null)
        {
            return VariantHelper.CastFrom(S7Values.ToServer(value, tag.Type, what));
        }

        if (!S7Values.Converted(tag.Type))
        {
            return VariantHelper.CastFrom(value);
        }

        if (value is not Array array || array.GetType().GetElementType() != tag.Type.HeldIn)
        {
            throw S7Values.NotFitting($"{what} holds {Describe(value)}, which is no array of {tag.Type}.");
        }

        Array server = ServerArray(tag.Type, array.Length);
        for (int i = 0; i < array.Length; i++)
        {
            server.SetValue(S7Values.ToServer(array.GetValue(i)!, tag.Type, $"{what}[{first + i}]"), i);
        }

        return S7Values.Is(tag.Type, SiemensTypes.DateAndTime) ? Variant.From(Matrix((byte[][])server).ToMatrixOf()) : VariantHelper.CastFrom<object>(server);
    }

    // An array of what the server takes for each element of the types
    // S7Values converts.
    private static Array ServerArray(PlcType type, int length)
    {
        if (S7Values.Is(type, SiemensTypes.Char))
        {
            return new byte[length];
        }

        if (S7Values.Is(type, SiemensTypes.Date) || S7Values.Is(type, SiemensTypes.WChar))
        {
            return new ushort[length];
        }

        return S7Values.Is(type, SiemensTypes.DateAndTime) ? new byte[length][] : new ExtensionObject[length];
    }

    // The elements of a value about to be written that one slice of its tag
    // carries, from offset; a value that is no array of the tag's elements
    // has no slices.
    public static Array Slice(object value, PlcTag whole, int offset, int count, string what)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(whole);

        if (value is not Array { Rank: 1 } array || array.Length != whole.Elements || array.GetType().GetElementType() != whole.Type.HeldIn)
        {
            throw S7Values.NotFitting($"{what} holds {Describe(value)} where {whole.Elements} elements of {whole.Type} are written.");
        }

        var slice = Array.CreateInstance(array.GetType().GetElementType()!, count);
        Array.Copy(array, offset, slice, 0, count);
        return slice;
    }

    // A slice just read, put in its place in the tag's whole array, made at
    // its first slice with the slice's element type.
    public static Array Join(Array? whole, Array slice, int elements, int offset)
    {
        ArgumentNullException.ThrowIfNull(slice);

        whole ??= Array.CreateInstance(slice.GetType().GetElementType()!, elements);
        Array.Copy(slice, 0, whole, offset, slice.Length);
        return whole;
    }

    // The rows of a matrix of bytes, each a DATE_AND_TIME as one value
    // holds it; anything else is no array of them.
    private static byte[][]? Rows(object? value)
    {
        if (value is not byte[,] matrix || matrix.GetLength(1) != S7Values.DateAndTimeLength)
        {
            return null;
        }

        var result = new byte[matrix.GetLength(0)][];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = new byte[S7Values.DateAndTimeLength];
            Buffer.BlockCopy(matrix, i * S7Values.DateAndTimeLength, result[i], 0, S7Values.DateAndTimeLength);
        }

        return result;
    }

    private static byte[,] Matrix(byte[][] rows)
    {
        var matrix = new byte[rows.Length, S7Values.DateAndTimeLength];
        for (int i = 0; i < rows.Length; i++)
        {
            Buffer.BlockCopy(rows[i], 0, matrix, i * S7Values.DateAndTimeLength, S7Values.DateAndTimeLength);
        }

        return matrix;
    }

    private static string Describe(object? value) => value switch
    {
        null => "nothing",
        Array { Rank: > 1 } matrix => $"a matrix of {string.Join(" by ", Enumerable.Range(0, matrix.Rank).Select(matrix.GetLength))}",
        Array array => $"{array.Length} elements",
        _ => value.GetType().Name
    };
}
