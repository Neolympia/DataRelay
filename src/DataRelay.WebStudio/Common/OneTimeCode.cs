using System.Security.Cryptography;
using System.Text;

namespace DataRelay.WebStudio.Common;

// A code that proves access to this machine: whoever can read where it was
// written. No 0/O or 1/I/L, since it is read off a log or a file and typed by
// hand; spaces around it and the case it is typed in do not count.
public static class OneTimeCode
{
    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    public static string New()
    {
        string code = RandomNumberGenerator.GetString(Alphabet, 10);
        return $"{code[..5]}-{code[5..]}";
    }

    public static bool Matches(string? expected, string? typed) =>
        expected is not null
        && typed is not null
        && CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(expected),
            Encoding.ASCII.GetBytes(typed.Trim().ToUpperInvariant()));
}
