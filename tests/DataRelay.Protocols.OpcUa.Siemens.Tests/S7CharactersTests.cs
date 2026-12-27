using DataRelay.Controllers.Siemens;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Pieces;
using Xunit;

namespace DataRelay.Protocols.OpcUa.Siemens.Tests;

// A single CHAR or WCHAR at the OPC UA border, in the form an S7-1500's
// server takes and gives.
public sealed class S7CharactersTests
{
    // A CHAR goes to the server as a Byte, the character's Latin-1 number,
    // and a WCHAR as a UInt16, its UTF-16 unit: exactly those types, since
    // the server refuses a CHAR sent as any other. Tried with 'a', 'é' and
    // 'ÿ' (the last of Latin-1) for CHAR, 'a' and 'α' for WCHAR. Risk: a
    // char the OPC UA library cannot send, or a CHAR widened to a UInt16
    // that the server answers with BadTypeMismatch.
    [Theory]
    [InlineData("Char", 'a', (byte)97)]
    [InlineData("Char", 'é', (byte)233)]
    [InlineData("Char", 'ÿ', (byte)255)]
    [InlineData("WChar", 'a', (ushort)97)]
    [InlineData("WChar", 'α', (ushort)0x3B1)]
    public void ACharacter_GoesAsTheServersType_AndComesBack(string typeName, char letter, object server)
    {
        PlcType type = SiemensTypes.Named(typeName)!;

        object sent = S7Characters.ToServer(letter, type, "x");

        Assert.Equal(server, sent);
        Assert.Equal(server.GetType(), sent.GetType());
        Assert.Equal(letter, S7Characters.FromServer(sent, type, "x"));
    }

    // A CHAR holds Latin-1 only: a character beyond it stops the run with
    // ValueNotConvertible rather than reach the PLC as another one. Tried
    // with 'Ā' (the first past Latin-1) and '€'. Risk: a byte cut from the
    // character's number, a different letter on the PLC.
    [Theory]
    [InlineData('Ā')]
    [InlineData('€')]
    public void ACharacterBeyondLatin1_IsNotWrittenToAChar(char letter)
    {
        TransactionException error = Assert.Throws<TransactionException>(() => S7Characters.ToServer(letter, SiemensTypes.Char, "x"));

        Assert.Equal(ErrorCode.ValueNotConvertible, error.Error.Code);
    }

    // What the server gives for a character is taken only in its own type:
    // a CHAR from a Byte, a WCHAR from a UInt16. Tried with a UInt16 for a
    // CHAR, a Byte for a WCHAR, a text and nothing. Risk: a number handed on
    // as a character's value, which the packet would carry as a number.
    [Theory]
    [InlineData("Char", (ushort)97)]
    [InlineData("WChar", (byte)97)]
    [InlineData("Char", "a")]
    [InlineData("WChar", null)]
    public void AValueOfAnotherType_IsNoCharacter(string typeName, object? value)
    {
        PlcType type = SiemensTypes.Named(typeName)!;

        TransactionException error = Assert.Throws<TransactionException>(() => S7Characters.FromServer(value, type, "x"));

        Assert.Equal(ErrorCode.ValueNotConvertible, error.Error.Code);
    }

    // What the server gave in place of a character is told by its start
    // alone. Tried with a text of a million characters. Risk: a server that
    // decides how long a line of the logs, of the page and of the answer to
    // the PLC is.
    [Fact]
    public void ALongValueOfAnotherType_IsToldByItsStart()
    {
        TransactionException error = Assert.Throws<TransactionException>(() => S7Characters.FromServer(new string('a', 1_000_000), SiemensTypes.Char, "x"));

        Assert.InRange(error.Error.Detail.Length, 1, 200);
    }
}
