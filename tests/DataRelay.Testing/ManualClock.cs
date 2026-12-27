namespace DataRelay.Testing;

// A clock a test moves by hand, so a quarter of an hour passes instantly.
public sealed class ManualClock : TimeProvider
{
    private DateTimeOffset _now = new(2026, 9, 24, 8, 0, 0, TimeSpan.Zero);
    private long _passed;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override DateTimeOffset GetUtcNow() => _now;

    public override long GetTimestamp() => _passed;

    public void Advance(TimeSpan by)
    {
        _now += by;
        _passed += by.Ticks;
    }

    // As when somebody corrects the computer's clock: no time passes.
    public void Set(TimeSpan by) => _now += by;
}
