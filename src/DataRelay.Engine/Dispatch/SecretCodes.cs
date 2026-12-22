namespace DataRelay.Engine.Dispatch;

// The codes of a credential a station names and cannot use. Each is a key the
// page translates, with its English text in web/src/i18n/en.ts; one code per
// sentence.
public static class SecretCodes
{
    public const string SecretNotSet = "config.secret.notSet";
    public const string SecretUnreadable = "config.secret.unreadable";
    public const string SecretOtherProvider = "config.secret.otherProvider";
}
