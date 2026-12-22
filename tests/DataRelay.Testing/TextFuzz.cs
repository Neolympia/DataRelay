using CsCheck;

namespace DataRelay.Testing;

// Text as people type it and programs hand it over, beyond the ASCII that
// CsCheck's own strings and characters keep to: controls, other alphabets,
// letters whose case maps outside ASCII or into more letters, white space
// other than a space, characters beyond the Basic Multilingual Plane as their
// pairs. Never half of a pair alone: every way into DataRelay is JSON, whose
// reader refuses one.
public static class TextFuzz
{
    private static readonly string[] Edges =
    [
        "\u212A", "\u00DF", "\u0131", "\u0130", "\u01C5", "\uFB00", "\u03A3", "\u03C2", "\u00A0", "\u2028", "\uFEFF",
        "\U0001F600", "\U00010428", "\U00010400",
    ];

    private static readonly Gen<string> Piece = Gen.OneOf(
        Gen.Char['\0', '\x7F'].Select(letter => letter.ToString()),
        Gen.Char['\x80', '\uD7FF'].Select(letter => letter.ToString()),
        Gen.Char['\uE000', '\uFFFF'].Select(letter => letter.ToString()),
        Gen.Int[0x10000, 0x10FFFF].Select(char.ConvertFromUtf32),
        Gen.Int[0, Edges.Length - 1].Select(at => Edges[at]));

    public static Gen<string> Any { get; } = Gen.Frequency((3, Gen.String[0, 4]), (4, Piece)).Array[0, 12].Select(string.Concat);
}
