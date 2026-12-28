namespace DataRelay.WebStudio.Access;

// How often a password is checked for an origin whose places are counted
// apart from each other: over loopback, where each name has its own count, and
// on one cable's link-local network, where one computer may take any address.
// No lock there ever adds up for somebody who gives a new name or address at
// each try, and each try costs a slow hash and an entry in the audit log. Past
// FreeWrong wrong passwords in the last Remembered, one check starts every
// Between: whoever is there waits, and nobody is shut out.
//
// Kept in memory alone: a restart gives FreeWrong more. Not thread-safe: the
// throttle asks it under its own lock.
public sealed class SignInPace(TimeProvider clock)
{
    public const int FreeWrong = 100;

    public static readonly TimeSpan Between = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan Remembered = TimeSpan.FromMinutes(15);

    private readonly Dictionary<string, Origin> _origins = new(StringComparer.Ordinal);

    // How long until a check may start, zero when it may now. Those going on
    // count as wrong until they end, or tries sent together would all pass.
    public TimeSpan Before(string origin)
    {
        Origin its = Of(origin);
        while (its.Wrong.TryPeek(out long first) && clock.GetElapsedTime(first) >= Remembered)
        {
            its.Wrong.Dequeue();
        }

        TimeSpan since = clock.GetElapsedTime(its.Started);
        return its.Wrong.Count + its.Checking < FreeWrong || since >= Between ? TimeSpan.Zero : Between - since;
    }

    public void Enter(string origin)
    {
        Origin its = Of(origin);
        its.Checking++;
        its.Started = clock.GetTimestamp();
    }

    public void Leave(string origin) => Of(origin).Checking--;

    // Only the last FreeWrong are needed to know whether there are as many.
    public void Failed(string origin)
    {
        Queue<long> wrong = Of(origin).Wrong;
        wrong.Enqueue(clock.GetTimestamp());
        if (wrong.Count > FreeWrong)
        {
            wrong.Dequeue();
        }
    }

    private Origin Of(string origin)
    {
        if (!_origins.TryGetValue(origin, out Origin? its))
        {
            _origins[origin] = its = new Origin();
        }

        return its;
    }

    private sealed class Origin
    {
        public Queue<long> Wrong { get; } = new();

        public int Checking { get; set; }

        public long Started { get; set; }
    }
}
