using DataRelay.Controllers.Siemens;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Pieces;
using Opc.Ua;
using Xunit;

namespace DataRelay.Protocols.OpcUa.Siemens.Tests;

// An array tag at the OPC UA border: which elements it asks for, and what it
// takes back from the server.
public sealed class S7ArraysTests
{
    private const string Address = "\"Linea\".\"Pesi\"";

    private static PlcTag Tag(PlcType type, int? elements, int start = 0) => new(Address, type, null, elements, start);

    // The range names the elements from Start, as OPC UA counts them: one
    // index alone for one element (a range of one, "4:4", is not valid OPC
    // UA), first and last for more, none for a single value. A DATE_AND_TIME
    // array, which the server holds as a matrix of eight bytes a row, names
    // every byte of its rows as well. Tried with 10 from 0, 3 from 5, 1 at 4
    // and no elements, of INT and of DATE_AND_TIME. Risk: one element too
    // many or too few on every read and write, or no data at all for an
    // array of DATE_AND_TIME.
    [Fact]
    public void Range_NamesTheElementsFromStart()
    {
        Assert.Equal("0:9", S7Arrays.Range(Tag(SiemensTypes.Int, 10)));
        Assert.Equal("5:7", S7Arrays.Range(Tag(SiemensTypes.Int, 3, 5)));
        Assert.Equal("4", S7Arrays.Range(Tag(SiemensTypes.Int, 1, 4)));
        Assert.Null(S7Arrays.Range(Tag(SiemensTypes.Int, null)));
        Assert.Equal("0:9,0:7", S7Arrays.Range(Tag(SiemensTypes.DateAndTime, 10)));
        Assert.Equal("5:7,0:7", S7Arrays.Range(Tag(SiemensTypes.DateAndTime, 3, 5)));
        Assert.Equal("4,0:7", S7Arrays.Range(Tag(SiemensTypes.DateAndTime, 1, 4)));
        Assert.Null(S7Arrays.Range(Tag(SiemensTypes.DateAndTime, null)));
    }

    // What the server gives for an array tag is taken only with exactly the
    // elements asked for; tried with 2 for 3, 4 for 3, a single value and
    // nothing. Risk: a short array read as the whole one, its missing
    // elements never noticed.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(-1)]
    [InlineData(0)]
    public void AnArrayOfOtherThanItsElements_IsRefused(int given)
    {
        Variant value = given switch { -1 => Variant.From((short)1), 0 => Variant.Null, _ => Variant.From(new short[given].ToArrayOf()) };

        TransactionException error = Assert.Throws<TransactionException>(() => S7Arrays.FromServer(value, Tag(SiemensTypes.Int, 3), "x", 0));

        Assert.Equal(ErrorCode.ValueNotConvertible, error.Error.Code);
    }

    // An array of numbers crosses with the values the server gives; an
    // array of dates is carried element by element as one date is, both
    // ways, a DATE_AND_TIME array as the matrix of bytes the server holds.
    // Tried with a short[] for INT, and DATE, DATE_AND_TIME and DTL arrays of
    // two moments. Risk: an array of dates passed as the raw UInt16, BCD
    // bytes or structures, which no procedure can read, or a DATE_AND_TIME
    // array in a form the server refuses.
    [Fact]
    public void Numbers_PassAsTheyAre_AndDates_AreCarriedElementByElement()
    {
        short[] ints = [1, 2, 3];
        Assert.Equal(ints, Assert.IsType<short[]>(S7Arrays.FromServer(Variant.From(ints.ToArrayOf()), Tag(SiemensTypes.Int, 3), "x", 0)));
        Assert.Equal(Variant.From(ints.ToArrayOf()), S7Arrays.ToServer(ints, Tag(SiemensTypes.Int, 3), "x"));

        DateTime[] moments = [new(2026, 11, 12, 10, 30, 15, 250), new(2001, 2, 3)];
        foreach (PlcType type in new[] { SiemensTypes.Date, SiemensTypes.DateAndTime, SiemensTypes.Dtl })
        {
            PlcTag tag = Tag(type, 2);
            DateTime[] expected = type == SiemensTypes.Date ? [.. moments.Select(moment => moment.Date)] : moments;

            Variant server = S7Arrays.ToServer(type == SiemensTypes.Date ? expected : moments, tag, "x");

            Assert.NotEqual(BuiltInType.DateTime, server.TypeInfo.BuiltInType);
            Assert.Equal(expected, S7Arrays.FromServer(server, tag, "x", 0));
        }

        Assert.True(S7Arrays.ToServer(moments, Tag(SiemensTypes.DateAndTime, 2), "x").TryGetValue(out MatrixOf<byte> matrix));
        Assert.Equal([2, 8], matrix.Dimensions);
    }

    // The slices of a value cover its elements from their offsets, and
    // joined at those offsets give the value back, of its element type; a
    // value that is no array of exactly the tag's elements is refused, never
    // sliced short. Tried with ten INTs in slices of 3, 3, 3 and 1, joined in
    // reverse order, then with nine values, ten LINTs and a single INT.
    // Risk: an element written or read in another's place, or a crash that
    // is no refusal.
    [Fact]
    public void Slices_CoverTheValue_AndJoinBackToIt()
    {
        PlcTag tag = Tag(SiemensTypes.Int, 10);
        short[] value = [.. Enumerable.Range(1, 10).Select(i => (short)i)];
        (int Offset, int Count)[] slices = [(9, 1), (6, 3), (3, 3), (0, 3)];

        Array? joined = null;
        foreach ((int offset, int count) in slices)
        {
            Array slice = S7Arrays.Slice(value, tag, offset, count, "x");
            Assert.Equal(value[offset..(offset + count)], slice);
            joined = S7Arrays.Join(joined, slice, 10, offset);
        }

        Assert.Equal(value, Assert.IsType<short[]>(joined));
        foreach (object wrong in new object[] { new short[9], new long[10], (short)1 })
        {
            TransactionException error = Assert.Throws<TransactionException>(() => S7Arrays.Slice(wrong, tag, 0, 3, "x"));
            Assert.Equal(ErrorCode.ValueNotConvertible, error.Error.Code);
        }
    }

    // An array of DATE_AND_TIME is taken only as the server holds it, a
    // matrix of rows of eight bytes, one per element: tried with a matrix of
    // rows of seven and with a plain array of eight-byte values. Risk: bytes
    // of the wrong shape read as dates, or a crash that is no refusal.
    [Fact]
    public void ADateAndTimeArrayOfAnotherShape_IsRefused()
    {
        PlcTag tag = Tag(SiemensTypes.DateAndTime, 2);
        Variant[] shapes = [Variant.From(new byte[2, 7].ToMatrixOf()), Variant.From(new[] { ByteString.From(new byte[8]), ByteString.From(new byte[8]) }.ToArrayOf())];

        foreach (Variant shape in shapes)
        {
            TransactionException error = Assert.Throws<TransactionException>(() => S7Arrays.FromServer(shape, tag, "x", 0));
            Assert.Equal(ErrorCode.ValueNotConvertible, error.Error.Code);
        }
    }

    // A single character, with no elements, is a char of the PLC's value as
    // the server gives it: CHAR from a byte and WCHAR from a UTF-16 unit, both
    // as the letter 'A' for 65. Risk: a CHAR tag read as the number 65 where
    // a letter is expected, or not read at all.
    [Fact]
    public void ASingleCharacter_IsReadAsTheLetterTheServerGives()
    {
        Assert.Equal('A', S7Arrays.FromServer(Variant.From((byte)65), Tag(SiemensTypes.Char, null), "x", 0));
        Assert.Equal('A', S7Arrays.FromServer(Variant.From((ushort)65), Tag(SiemensTypes.WChar, null), "x", 0));
    }

    // An array of characters is carried element by element as one character
    // is: CHAR as the bytes of Latin-1, WCHAR as UTF-16 units, both ways; a
    // character beyond Latin-1 into a CHAR array stops the run. Tried with
    // 'a' and 'é' for CHAR, 'a' and 'α' for WCHAR, then '€' in a CHAR array.
    // Risk: a char[] the OPC UA library cannot send at all, or a character
    // turned into another one on the PLC.
    [Fact]
    public void Characters_AreCarriedElementByElement()
    {
        PlcTag chars = Tag(SiemensTypes.Char, 2);
        PlcTag wide = Tag(SiemensTypes.WChar, 2);

        char[] latin = ['a', 'é'];
        Variant latinBytes = Variant.From(new byte[] { 97, 233 }.ToArrayOf());
        char[] greek = ['a', 'α'];
        Variant greekUnits = Variant.From(new ushort[] { 97, 0x3B1 }.ToArrayOf());
        char[] euro = ['a', '€'];

        Assert.Equal(latinBytes, S7Arrays.ToServer(latin, chars, "x"));
        Assert.Equal(latin, S7Arrays.FromServer(latinBytes, chars, "x", 0));
        Assert.Equal(greekUnits, S7Arrays.ToServer(greek, wide, "x"));
        Assert.Equal(greek, S7Arrays.FromServer(greekUnits, wide, "x", 0));

        TransactionException error = Assert.Throws<TransactionException>(() => S7Arrays.ToServer(euro, chars, "x"));
        Assert.Equal(ErrorCode.ValueNotConvertible, error.Error.Code);
    }
}
