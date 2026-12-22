namespace DataRelay.WebStudio.Unlock;

public enum UnlockOutcome
{
    Unlocked,

    // A wrong name or a wrong password, never told apart.
    Refused,

    // Too many wrong answers in a row: no password is even tried meanwhile.
    Shut,

    // Another answer is being checked.
    Busy,
    AlreadyUnlocked,

    // The key's file cannot be read: a drive or a permission, put right with
    // nothing lost.
    OutOfReach
}
