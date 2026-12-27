using System.Globalization;
using System.Text;

namespace DataRelay.WebStudio.Access;

// What an account may be called. The audit log, the approvals and the
// versions name people by it alone, so a new name holds only what is seen and
// what cannot be taken for something else: letters of any language, digits,
// spaces and . - _ ' @, with no character that leaves no mark and no letters
// of two alphabets that look alike. It is also a segment of the routes' paths
// (/api/users/{name}), where a slash never arrives as one.
//
// Names already kept are held to less (IsKept): an account made under a
// looser rule goes on working.
public static class AccountName
{
    public const int MaxLength = 64;

    private const string Signs = " .-_'@";
    private const char CurvedApostrophe = (char)0x2019;

    // Letters and marks by their category that are not drawn: the fillers of
    // Hangul, two vowels of Khmer, the joiner of graphemes.
    private static readonly HashSet<int> Unseen = [0x034F, 0x115F, 0x1160, 0x17B4, 0x17B5];

    // The alphabets whose letters are drawn alike (Latin, Greek, Cyrillic,
    // Coptic, Armenian, Cherokee, Lisu), each by its blocks.
    private static readonly (int First, int Last)[][] LookAlike =
    [
        [(0x0041, 0x02AF), (0x1E00, 0x1EFF), (0x2C60, 0x2C7F), (0xA720, 0xA7FF), (0xAB30, 0xAB6F)],
        [(0x0370, 0x03FF), (0x1F00, 0x1FFF)],
        [(0x0400, 0x052F), (0x1C80, 0x1C8F), (0x2DE0, 0x2DFF), (0xA640, 0xA69F)],
        [(0x2C80, 0x2CFF)],
        [(0x0530, 0x058F)],
        [(0x13A0, 0x13FF), (0xAB70, 0xABBF)],
        [(0xA4D0, 0xA4FF), (0x11FB0, 0x11FBF)],
    ];

    // A name as it is kept and compared, whichever keyboard typed it: a full
    // width letter as its plain one, an accent as part of its letter, a curved
    // apostrophe straight, one space between words.
    public static string Folded(string typed)
    {
        ArgumentNullException.ThrowIfNull(typed);
        try
        {
            string plain = typed.Normalize(NormalizationForm.FormKC).Replace(CurvedApostrophe, '\'');
            return string.Join(' ', plain.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim();
        }
        catch (ArgumentException)
        {
            // Half a character, which no new name holds.
            return typed.Trim();
        }
    }

    // Whether what was typed names this account. As it is written first: two
    // accounts kept under looser rules may fold into one.
    public static bool AreTheSame(string kept, string typed)
    {
        ArgumentNullException.ThrowIfNull(kept);
        ArgumentNullException.ThrowIfNull(typed);
        return kept.Equals(typed.Trim(), StringComparison.OrdinalIgnoreCase)
            || Folded(kept).Equals(Folded(typed), StringComparison.OrdinalIgnoreCase);
    }

    public static string NewOrRefuse(string? name)
    {
        string folded = Folded(name ?? string.Empty);
        if (!FitsOneLine(folded))
        {
            throw new AccountRefusedException("access.nameRequired", $"A name is needed, at most {MaxLength} characters on one line.");
        }

        if (IsDotSegment(folded))
        {
            throw new AccountRefusedException("access.nameIsDots", "A name cannot be '.' or '..'.");
        }

        if (!HoldsOnlyWhatIsSeen(folded))
        {
            throw new AccountRefusedException("access.nameCharacters", "A name holds letters of any language, digits, spaces and . - _ ' @, and nothing else.");
        }

        return MixesAlphabets(folded)
            ? throw new AccountRefusedException("access.nameAlphabets", "A name is written in one alphabet: the letters of some, such as Latin, Greek and Cyrillic, look alike, so they do not go together.")
            : folded;
    }

    public static bool IsKept(string name) => name == name.Trim() && FitsOneLine(name) && !IsDotSegment(name);

    private static bool FitsOneLine(string name) => name.Length is > 0 and <= MaxLength && !name.Any(char.IsControl);

    // A URI resolves "." and ".." in a path: the account could not be reached.
    private static bool IsDotSegment(string name) => name is "." or "..";

    // A mark that joins its letter goes only where the letter is not of the
    // look-alike alphabets: their accented letters are single characters once
    // folded, and any other mark is one drawn over a name to change its look.
    private static bool HoldsOnlyWhatIsSeen(string name)
    {
        bool takesMarks = false;
        foreach (Rune rune in name.EnumerateRunes())
        {
            if (Unseen.Contains(rune.Value) || !(IsLetter(rune) || IsDigitOrSign(rune) || (takesMarks && IsMark(rune))))
            {
                return false;
            }

            takesMarks = !IsDigitOrSign(rune) && AlphabetOf(rune) < 0;
        }

        return true;
    }

    // The letters from 02B0 to 02FF are small signs, an apostrophe and a
    // colon among them. Those from 1D00 to 1DBF, 0251 and 0261 write sounds,
    // no language, and are drawn as plain Latin ones.
    private static bool IsLetter(Rune rune) =>
        Rune.IsLetter(rune) && rune.Value is not ((>= 0x02B0 and <= 0x02FF) or (>= 0x1D00 and <= 0x1DBF) or 0x0251 or 0x0261);

    private static bool IsDigitOrSign(Rune rune) =>
        Rune.IsDigit(rune) || (rune.IsAscii && Signs.Contains((char)rune.Value, StringComparison.Ordinal));

    // The selectors of a letter's variant are marks that draw nothing.
    private static bool IsMark(Rune rune) =>
        Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark
        && rune.Value is not ((>= 0x180B and <= 0x180F) or (>= 0xFE00 and <= 0xFE0F) or (>= 0xE0100 and <= 0xE01EF));

    private static bool MixesAlphabets(string name) =>
        name.EnumerateRunes().Where(Rune.IsLetter).Select(AlphabetOf).Where(alphabet => alphabet >= 0).Distinct().Count() > 1;

    // Which of the look-alike alphabets a letter is of, -1 for any other.
    private static int AlphabetOf(Rune rune) =>
        Array.FindIndex(LookAlike, blocks => blocks.Any(block => rune.Value >= block.First && rune.Value <= block.Last));
}
