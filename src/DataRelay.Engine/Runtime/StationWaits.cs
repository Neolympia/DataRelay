namespace DataRelay.Engine.Runtime;

// How long a station waits for its PLC where others wait for the station: a
// PLC may keep its session alive and still take minutes to answer.
public sealed record StationWaits
{
    // Before the first attempt to connect again; it doubles from there.
    public TimeSpan Backoff { get; init; } = TimeSpan.FromSeconds(1);

    // How long an attempt to connect keeps the turn it shares with the other
    // stations: a PLC in service answers well within it, and past it the
    // attempt goes on without.
    public TimeSpan ConnectTurn { get; init; } = TimeSpan.FromSeconds(5);

    // How long a change waits for a station still being armed, before the
    // arming is given up and starts over with the change made.
    public TimeSpan ArmingPatience { get; init; } = TimeSpan.FromSeconds(10);

    // How long a change may take to arm its transactions on the session at
    // work, all of them together, before the station starts over on a fresh
    // one, where nobody waits for it.
    public TimeSpan RevisionArming { get; init; } = TimeSpan.FromSeconds(30);
}
