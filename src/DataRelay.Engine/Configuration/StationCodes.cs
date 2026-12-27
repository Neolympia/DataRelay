namespace DataRelay.Engine.Configuration;

// The codes of a station as a whole: its file, its settings, the link to its
// PLC and its database, and the set of stations. Each is a key the page
// translates, with its English text in web/src/i18n/en.ts; one code per
// sentence.
public static class StationCodes
{
    public const string DuplicateTransactionName = "config.duplicate.transactionName";
    public const string FileUnreadable = "config.file.unreadable";
    public const string FileInvalidJson = "config.file.invalidJson";
    public const string FileNoStation = "config.file.noStation";
    public const string FileInClear = "config.file.inClear";
    public const string StationConcurrencyBelowOne = "config.station.concurrencyBelowOne";
    public const string StationConcurrencyRange = "config.station.concurrencyRange";
    public const string StationNoTransactions = "config.station.noTransactions";
    public const string StationTooManyWatchedTags = "config.station.tooManyWatchedTags";
    public const string StationTransactionMissing = "config.station.transactionMissing";
    public const string StationTimeoutsMissing = "config.station.timeoutsMissing";
    public const string StationConnectionNameInvalid = "config.station.connectionNameInvalid";
    public const string StationControllerUnknown = "config.station.controllerUnknown";
    public const string StationPlcMissing = "config.station.plcMissing";
    public const string StationPlcUnsupported = "config.station.plcUnsupported";
    public const string StationDatabaseMissing = "config.station.databaseMissing";
    public const string StationSetTooMany = "config.station.setTooMany";
    public const string StationNameIsDots = "config.station.nameIsDots";
    public const string StationNameTooLong = "config.station.nameTooLong";
    public const string StationNameClash = "config.station.nameClash";
    public const string StationPlcUnknown = "config.station.plcUnknown";
    public const string StationPlcMany = "config.station.plcMany";
    public const string StationDatabaseUnknown = "config.station.databaseUnknown";
    public const string StationDatabaseMany = "config.station.databaseMany";
}
