namespace DataRelay.WebStudio.KeyCopy;

// A rule a copy's password breaks, in the order the page lists them. The
// page names the same rules in camelCase (web/src/keyCopy/copyPassword.ts).
public enum CopyPasswordProblem
{
    // Holds a lone surrogate, which is no character and cannot be normalized.
    Malformed,
    TooShort,
    TooLong,
    NoUppercase,
    NoLowercase,
    NoDigit,

    // No character outside letters with case and decimal digits.
    NoOther,

    // More equal characters in a row than allowed.
    Repeated,

    // One of the common passwords, whatever its case.
    Common,

    // Holds the product's name, the account's name or the computer's name.
    ContextWord,
}
