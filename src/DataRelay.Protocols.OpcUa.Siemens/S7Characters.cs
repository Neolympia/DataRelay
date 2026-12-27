using DataRelay.Controllers.Siemens;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Pieces;

namespace DataRelay.Protocols.OpcUa.Siemens;

// How an S7-1500's OPC UA server carries its single characters, seen on a
// 1518 V3.1 on the test bench: a CHAR as a Byte, the character of the same
// number, a WCHAR as a UInt16, one UTF-16 unit, alone or in an array. A
// character past a byte has no CHAR: it stops the run with
// ValueNotConvertible instead of reaching the PLC as some other character.
internal static class S7Characters
{
    public static bool Carries(PlcType type) => S7Values.Is(type, SiemensTypes.Char) || S7Values.Is(type, SiemensTypes.WChar);

    public static object FromServer(object? value, PlcType type, string what) => value switch
    {
        byte code when S7Values.Is(type, SiemensTypes.Char) => (char)code,
        ushort unit when S7Values.Is(type, SiemensTypes.WChar) => (char)unit,
        _ => throw S7Values.NotFitting($"{what} holds {Describe(value)}, which is no {type}.")
    };

    // PlcConvert has already made the value a char.
    public static object ToServer(object value, PlcType type, string what)
    {
        if (value is not char letter)
        {
            throw S7Values.NotFitting($"{what} holds {Describe(value)}, which is no {type}.");
        }

        if (S7Values.Is(type, SiemensTypes.WChar))
        {
            return (ushort)letter;
        }

        // Boxed as a byte: the server refuses a UInt16 for a CHAR.
        return letter <= byte.MaxValue
            ? (byte)letter
            : throw S7Values.NotFitting($"{what} gets '{letter}' (U+{(int)letter:X4}), which no byte of a {type} carries.");
    }

    private static string Describe(object? value) => value is null ? "nothing" : $"{ForeignText.Abridged($"{value}")} ({value.GetType().Name})";
}
