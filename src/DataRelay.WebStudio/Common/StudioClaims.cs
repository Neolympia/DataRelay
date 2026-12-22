namespace DataRelay.WebStudio.Common;

// What a signed-in principal carries besides its name, written where it signs
// in and read wherever a request has to say who made it.
public static class StudioClaims
{
    public const string Capability = "datarelay:capability";

    // Which of a service's keys made the call, so the audit log can tell a
    // leaked key from the others.
    public const string Key = "datarelay:key";
}
