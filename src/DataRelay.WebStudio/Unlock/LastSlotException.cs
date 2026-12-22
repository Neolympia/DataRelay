namespace DataRelay.WebStudio.Unlock;

// Taking away the last slot of the data key: a file of no slots would open
// for nobody, and the next start would stay locked for good.
public sealed class LastSlotException : InvalidOperationException
{
    public LastSlotException()
        : base("The last slot of the data key is not taken away.")
    {
    }

    public LastSlotException(string message)
        : base(message)
    {
    }

    public LastSlotException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
