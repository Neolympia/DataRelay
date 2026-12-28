namespace DataRelay.WebStudio.Audit;

// What an entry records. The names are written to the log, which is kept for
// good, so a name once used never changes meaning or spelling; a new kind of
// event gets a new name.
//
// A change of interface language is left out on purpose: it decides nothing
// about what anybody may do, and would only bury the entries that matter.
public enum AuditAction
{
    StationSaved,
    StationDeleted,
    StationApplied,
    StationTakenOffline,

    // A version of a station that ran before put to work again; Detail names
    // it and the number it runs under now.
    StationVersionApplied,

    // A station's saved file let online by somebody who did not save it;
    // Changes says what it would change of what ran then.
    StationApproved,

    // From here on a saved file needs that approval, or no longer does.
    FourEyesOn,
    FourEyesOff,
    AccountCreated,
    AccountRemoved,
    RolesChanged,
    PasswordChanged,

    // An owner's password set over the local channel by whoever administers
    // the computer, with no account signed in.
    OwnerRecovered,
    KeyCreated,
    KeyRevoked,
    SignedIn,
    SignedOut,

    // A wrong password, whether given to sign in or to change one's own:
    // either way somebody may be guessing at it.
    WrongPassword,
    LockedOut,

    // A PLC certificate, named by its thumbprint: let connect, no longer
    // let connect, or removed from those waiting for a decision.
    CertificateTrusted,
    CertificateDistrusted,
    CertificateDiscarded,

    // A string's declared length asked of a PLC, written before the first
    // probe is sent; the answer, pointing back at it through Refers, says
    // what was found, or that the PLC took a probe as a write.
    StringLengthAsked,
    StringLengthAnswered,

    // A key copy written for download; Detail names the key it holds
    // (DataSeal.IdOf), which does not reveal it.
    KeyCopyExported,

    // A snapshot of the data folder written for download; read and put aside
    // for the next start; put aside no longer; and put in place by a start.
    // Detail gives names and counts, never a value.
    SnapshotExported,
    SnapshotImported,
    SnapshotRestoreCancelled,
    SnapshotRestored,

    // A credential kept encrypted, set or replaced, or removed; Target names
    // it, and its value is recorded nowhere.
    CredentialSet,
    CredentialRemoved,

    // Everything kept under a data key that would no longer open set aside,
    // with the key, to start again as a new installation; Detail names the
    // folder it went to.
    StartedOver,

    // The data key of a key copy put in place of one that would not open;
    // Detail names the folder the old key went to, then the key put back
    // (DataSeal.IdOf).
    DataKeyRestored,

    // The data key, kept under the administrators' passwords, unlocked at a
    // start by the one named; Detail says where from, the page or the
    // terminal, and how many wrong answers came before.
    DataKeyUnlocked,

    // The data key put under the passwords of the administrator named, or
    // back under the system's own protection, so the next start asks for a
    // password or needs nobody.
    KeyPasswordsOn,
    KeyPasswordsOff,

    // While the data key is under passwords, a slot of it given to the
    // administrator named, at their sign-in, or taken away from them before
    // their role, their account or their password is changed by somebody
    // else: the log says who can unlock it, and since when.
    KeySlotGiven,
    KeySlotTakenAway,

    // At the first start, the data key of a key copy put in place of the one
    // made there, and a snapshot taken under it put aside for the next
    // start; Detail names the folder what was kept under the key made there
    // went to, the key put in (DataSeal.IdOf) and what the snapshot holds.
    InstallationRestored,

    // The server the log is copied to set, changed or removed; DataRelay's
    // own note that the copy has stopped reaching it, and that it does again.
    AuditCopyChanged,
    AuditCopyInterrupted,
    AuditCopyResumed,

    // The log was found to end before what the server already holds: its
    // newest lines or files were removed, or an older copy of them put back.
    AuditCopyLogShorter,

    // Nothing says any more which entry was the last written: what DataRelay
    // keeps to tell a log whose newest entries were removed was taken away,
    // or a version that did not keep it wrote the log.
    AuditEndUnknown,

    // Nothing was left of the log though its month was not over: whoever
    // removed the months did not archive them. The entries lost end at the one
    // before this, and the check reports this one as out of the chain for as
    // long as the log starts with it.
    AuditEndMissing,

    // Pasted process logs read back with the plant's names beside their
    // aliases, which undoes what the aliases are for. Detail lists the aliases
    // told back, each once; neither their values nor the text are recorded,
    // or the log would hold what the aliases keep out of the process logs.
    LogsTranslated,

    // A search of devices begun on the plant's network; Detail lists the
    // networks and ranges it goes through, never what was typed for its
    // probes, which may be a password.
    DeviceSearchStarted,

    // A change whose entry was written but which then did not complete;
    // Refers names that entry.
    ChangeFailed
}
