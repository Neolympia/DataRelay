namespace DataRelay.WebStudio.Common;

// Why a change was made, as a request carries it and the audit log keeps it.
// Whether one is required is the change's own rule; how long one may be is
// the same for every reason the log keeps.
public sealed record ChangeReason(string? Reason)
{
    public const int MaxLength = 1000;

    // The reason as the log keeps it: trimmed, and null when nothing was said.
    public static string? Given(string? reason) => string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();

    public static bool IsTooLong(string reason)
    {
        ArgumentNullException.ThrowIfNull(reason);
        return reason.Length > MaxLength;
    }
}
