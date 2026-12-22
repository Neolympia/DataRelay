namespace DataRelay.WebStudio.Unlock;

// How the data key was unlocked, one type per way, so only a password names an
// account and counts the wrong answers before it.
public abstract record Unlocked
{
    private Unlocked()
    {
    }

    public sealed record ByPassword(string Name, UnlockWay Way, int FailedBefore) : Unlocked;

    // A key copy went back and the page wrote its entry in the audit log.
    public sealed record ByKeyCopy : Unlocked;

    // A key copy went back but its entry in the audit log may not have been
    // written, so the start writes one.
    public sealed record ByKeyCopyUnrecorded : Unlocked;
}
