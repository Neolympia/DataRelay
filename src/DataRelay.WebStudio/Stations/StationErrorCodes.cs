namespace DataRelay.WebStudio.Stations;

// Every code a ConfigurationError of the studio's own checks can carry (the
// engine's are with what makes them, and each piece lists its own). Each is a
// key the page translates, so a code is added here together with its English
// text in web/src/i18n/en.ts.
// One code per sentence: a word slotted into a sentence cannot be translated.
public static class StationErrorCodes
{
    public const string NameRequired = "config.edit.nameRequired";
    public const string NameTaken = "config.edit.nameTaken";
    public const string ChangedMeanwhile = "config.edit.changedMeanwhile";
    public const string FieldUnknown = "config.edit.fieldUnknown";
    public const string ChoiceUnknown = "config.edit.choiceUnknown";
    public const string NotAStationDetail = "config.edit.notAStationDetail";
    public const string NotAStation = "config.edit.notAStation";
    public const string TooLarge = "config.edit.tooLarge";
    public const string TooManySaved = "config.edit.tooManySaved";
    public const string NameRunning = "config.edit.nameRunning";
    public const string NotRunning = "config.edit.notRunning";
    public const string IdInvalid = "config.edit.idInvalid";
    public const string ReasonRequired = "config.edit.reasonRequired";
    public const string NoFile = "config.edit.noFile";
    public const string NoVersion = "config.edit.noVersion";
    public const string NotApproved = "config.edit.notApproved";
    public const string StampRequired = "config.edit.stampRequired";
    public const string ComparedMeanwhile = "config.edit.comparedMeanwhile";
    public const string ApprovedByAPerson = "config.edit.approvedByAPerson";
    public const string NothingToApprove = "config.edit.nothingToApprove";
    public const string SavedByUnknown = "config.edit.savedByUnknown";
    public const string SavedByKey = "config.edit.savedByKey";
    public const string OwnChange = "config.edit.ownChange";
    public const string CannotSeal = "config.edit.cannotSeal";
    public const string CredentialSpellings = "config.edit.credentialSpellings";
    public const string SignatureNotFound = "config.signature.notFound";
    public const string SignatureUnreachable = "config.signature.unreachable";
    public const string SignatureLoginRefused = "config.signature.loginRefused";
    public const string SignatureTimeout = "config.signature.timeout";
    public const string SignatureUnknownParameter = "config.signature.unknownParameter";
    public const string SignatureTypeDiffers = "config.signature.typeDiffers";
    public const string SignatureUnsupportedType = "config.signature.unsupportedType";
    public const string SignatureBelongsInOutputs = "config.signature.belongsInOutputs";
    public const string SignatureBelongsInInputs = "config.signature.belongsInInputs";
    public const string SignatureExtraParameter = "config.signature.extraParameter";
}
