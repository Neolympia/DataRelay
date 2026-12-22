namespace DataRelay.Engine.Secrets;

public enum DataKeyState
{
    // None made yet and nothing kept, or nothing on this system can keep one.
    Absent,
    Usable,

    // It will not open: restored from another machine or another account,
    // damaged, or gone while credentials remain.
    Unreadable,

    // It cannot be read now: refused to this account, held by another
    // program, on a drive this computer cannot reach, or with what protects
    // it out of reach. Put right by giving access, or bringing back the drive
    // or what protects it, with nothing lost.
    OutOfReach,

    // Kept under passwords nobody has given since the process started: it
    // opens once somebody does, so it is neither lost nor to be replaced.
    Locked
}
