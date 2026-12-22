namespace DataRelay.Testing;

// A clock a test moves by hand, so a quarter of an hour passes instantly.
public sealed class ManualClock : TimeProvider
{
    private DateTimeOffset _now = new(2026, 9, 24, 8, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}
