namespace DataRelay.Engine.Diagnostics;

// How the PLC and database boundaries report a failure to the runner: the
// error already carries its code, so the runner never has to interpret a
// driver exception itself.
public sealed class TransactionException : Exception
{
    public TransactionException(TransactionError error)
        : base(error?.Detail)
    {
        ArgumentNullException.ThrowIfNull(error);
        Error = error;
    }

    public TransactionException(TransactionError error, Exception? innerException)
        : base(error?.Detail, innerException)
    {
        ArgumentNullException.ThrowIfNull(error);
        Error = error;
    }

    public TransactionError Error { get; }
}
