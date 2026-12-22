namespace DataRelay.WebStudio.Audit;

// The log could not be written. Whatever was about to change must not: a
// change nobody can later account for is worse than one refused today.
public sealed class AuditUnavailableException : Exception
{
    public AuditUnavailableException()
        : base("The audit log cannot be written; no change is allowed until it can.")
    {
    }

    public AuditUnavailableException(string message)
        : base(message)
    {
    }

    public AuditUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public AuditUnavailableException(Exception innerException)
        : this("The audit log cannot be written; no change is allowed until it can.", innerException)
    {
    }
}
