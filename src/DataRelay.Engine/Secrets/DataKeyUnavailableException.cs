namespace DataRelay.Engine.Secrets;

// The data key does not open where something kept under it is needed to
// start: the caller refuses the start with a reason instead of a stack trace.
public sealed class DataKeyUnavailableException : Exception
{
    public DataKeyUnavailableException()
    {
    }

    public DataKeyUnavailableException(string message)
        : base(message)
    {
    }

    public DataKeyUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
