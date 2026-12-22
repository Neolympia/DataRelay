namespace DataRelay.Engine.Secrets;

// What a keeper throws while the key it holds waits for a password, so the key
// reads as locked rather than lost.
public sealed class DataKeyLockedException : Exception
{
    public DataKeyLockedException()
        : base("The data key is kept under passwords and has not been unlocked yet.")
    {
    }

    public DataKeyLockedException(string message)
        : base(message)
    {
    }

    public DataKeyLockedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
