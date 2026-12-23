namespace DataRelay.WebStudio.Common;

// How long nobody may try again after too many wrong passwords: longer with
// each further one, so a mistyped password costs a minute while guessing slows
// to four tries an hour.
public static class WrongPasswordWait
{
    private static readonly TimeSpan[] Waits =
    [
        TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(8), TimeSpan.FromMinutes(15)
    ];

    public static TimeSpan Longest => Waits[^1];

    // The number of wrong passwords that brings on the longest wait; counting
    // past it changes nothing.
    public static int MostCounted(int allowed) => allowed + Waits.Length - 1;

    // Null while fewer are wrong than the number that shuts the door.
    public static TimeSpan? After(int wrong, int allowed) =>
        wrong < allowed ? null : Waits[Math.Min(wrong, MostCounted(allowed)) - allowed];
}
