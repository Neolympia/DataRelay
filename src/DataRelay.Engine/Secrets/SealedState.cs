namespace DataRelay.Engine.Secrets;

public enum SealedState
{
    Absent,
    Sealed,

    // A file is there but will not open: restored from another machine or
    // another account, damaged, renamed, or out of this account's reach.
    Unreadable
}
