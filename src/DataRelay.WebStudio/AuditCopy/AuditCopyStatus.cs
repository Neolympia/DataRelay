namespace DataRelay.WebStudio.AuditCopy;

// What the page shows about the copy. Problem and Since are set only while the
// server cannot be reached; CopiedThrough is the last entry written to the
// server.
public sealed record AuditCopyStatus(AuditCopyState State, AuditCopyProblem? Problem, DateTimeOffset? Since, long CopiedThrough)
{
    public static readonly AuditCopyStatus Off = new(AuditCopyState.Off, null, null, 0);
}

public enum AuditCopyState
{
    Off,
    Connecting,
    Copying,
    Lost
}

public enum AuditCopyProblem
{
    // The server did not answer, closed the connection or stopped reading.
    Unreachable,

    // The server answered with a certificate this side does not trust, or
    // one issued to another name.
    Certificate,

    // The settings' own file could not be read, so nothing is being copied.
    Settings,

    // This side could not read the log.
    Local
}
