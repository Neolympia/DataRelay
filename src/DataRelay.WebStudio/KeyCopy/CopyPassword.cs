using System.Buffers;
using System.Collections.Frozen;
using System.Globalization;
using System.Text;
using System.Text.Json;
using DataRelay.Engine.Secrets;

namespace DataRelay.WebStudio.KeyCopy;

// The rules of the password that protects a key copy, or a snapshot when its
// maker gives one. The server decides with them; the page shows the same
// rules while the password is typed (web/src/keyCopy/copyPassword.ts), and
// both are tested on the cases of web/src/keyCopy/passwordCases.json.
//
// A file under a password is attacked offline, with no lock after wrong attempts, so
// the rules are the strictest of the sources read: NIST SP 800-63B-4 for the
// length, every character allowed and the list of common passwords; the DISA
// STIG for the four classes and at most three equal characters in a row.
public static class CopyPassword
{
    private const int MinLength = 15;
    private const int MaxLength = 128;
    private const int MaxRepeat = 3;

    // A word of the context shorter than this is not looked for: a one-letter
    // account name would forbid nearly every password. Windows skips account
    // names shorter than three characters in its complexity rule for the same
    // reason.
    private const int MinContextWord = 3;

    private const string Product = "DataRelay";

    private static readonly Lazy<FrozenSet<string>> CommonPasswords = new(LoadCommonPasswords);

    // Every rule the password breaks, in a fixed order. The context is the
    // words a guesser tries first beside the product's name: the exporting
    // account's name and the computer's name.
    public static IReadOnlyList<CopyPasswordProblem> Problems(Secret password, IEnumerable<string> context)
    {
        ArgumentNullException.ThrowIfNull(password);
        ArgumentNullException.ThrowIfNull(context);

        string typed = password.Reveal();
        if (!IsText(typed))
        {
            return [CopyPasswordProblem.Malformed];
        }

        // The same password typed on another keyboard may come in another
        // Unicode form; the file is encrypted under NFC, so the rules count
        // NFC too, in characters rather than UTF-16 units.
        string normalized = typed.Normalize(NormalizationForm.FormC);
        Rune[] characters = [.. normalized.EnumerateRunes()];
        List<CopyPasswordProblem> problems = [];

        if (characters.Length < MinLength)
        {
            problems.Add(CopyPasswordProblem.TooShort);
        }

        if (characters.Length > MaxLength)
        {
            problems.Add(CopyPasswordProblem.TooLong);
        }

        if (!characters.Any(c => Rune.GetUnicodeCategory(c) == UnicodeCategory.UppercaseLetter))
        {
            problems.Add(CopyPasswordProblem.NoUppercase);
        }

        if (!characters.Any(c => Rune.GetUnicodeCategory(c) == UnicodeCategory.LowercaseLetter))
        {
            problems.Add(CopyPasswordProblem.NoLowercase);
        }

        if (!characters.Any(c => Rune.GetUnicodeCategory(c) == UnicodeCategory.DecimalDigitNumber))
        {
            problems.Add(CopyPasswordProblem.NoDigit);
        }

        if (!characters.Any(c => Rune.GetUnicodeCategory(c) is not (UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.DecimalDigitNumber)))
        {
            problems.Add(CopyPasswordProblem.NoOther);
        }

        if (LongestRun(characters) > MaxRepeat)
        {
            problems.Add(CopyPasswordProblem.Repeated);
        }

        string lower = normalized.ToLowerInvariant();
        if (CommonPasswords.Value.Contains(lower))
        {
            problems.Add(CopyPasswordProblem.Common);
        }

        // A context word is refused anywhere inside the password: each is
        // shorter than the minimum length, so only an exact match would never
        // refuse anything.
        IEnumerable<string> words = context.Prepend(Product)
            .Select(word => word.Trim().Normalize(NormalizationForm.FormC))
            .Where(word => word.EnumerateRunes().Count() >= MinContextWord);
        if (words.Any(word => lower.Contains(word.ToLowerInvariant(), StringComparison.Ordinal)))
        {
            problems.Add(CopyPasswordProblem.ContextWord);
        }

        return problems;
    }

    // Whole characters only: every surrogate in a pair.
    private static bool IsText(string typed)
    {
        for (ReadOnlySpan<char> rest = typed; !rest.IsEmpty;)
        {
            if (Rune.DecodeFromUtf16(rest, out _, out int used) != OperationStatus.Done)
            {
                return false;
            }

            rest = rest[used..];
        }

        return true;
    }

    private static int LongestRun(Rune[] characters)
    {
        int longest = 0;
        int run = 0;
        for (int i = 0; i < characters.Length; i++)
        {
            run = i > 0 && characters[i] == characters[i - 1] ? run + 1 : 1;
            longest = Math.Max(longest, run);
        }

        return longest;
    }

    // The page bundles the same file, so the two can never hold different
    // lists.
    private static FrozenSet<string> LoadCommonPasswords()
    {
        using Stream file = typeof(CopyPassword).Assembly.GetManifestResourceStream("DataRelay.WebStudio.KeyCopy.commonPasswords.json")
            ?? throw new InvalidOperationException("The list of common passwords is missing from the program.");
        using JsonDocument list = JsonDocument.Parse(file);
        return list.RootElement.GetProperty("entries").EnumerateArray()
            .Select(entry => entry.GetString()!.ToLowerInvariant())
            .ToFrozenSet(StringComparer.Ordinal);
    }
}
