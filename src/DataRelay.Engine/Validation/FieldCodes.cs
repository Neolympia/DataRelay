namespace DataRelay.Engine.Validation;

// The codes of the rules every part of a station file shares (timeouts,
// required values, sections), and of a list cut short. Like every code a
// ConfigurationError carries, each is a key the page translates, with its
// English text in web/src/i18n/en.ts: one code per sentence, since a word
// slotted into a sentence cannot be translated.
public static class FieldCodes
{
    public const string TimeoutNotPositive = "config.timeout.notPositive";
    public const string ValueRequired = "config.value.required";
    public const string SectionUnreadable = "config.section.unreadable";
    public const string MoreProblems = "config.moreProblems";
}
