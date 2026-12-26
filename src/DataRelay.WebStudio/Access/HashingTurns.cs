namespace DataRelay.WebStudio.Access;

// Checking a password keeps a processor busy for as long as its hash is slow,
// which is the point of it, and anyone may ask for a check: only so many go
// on at once, and the others wait, so that the runs keep processors of their
// own whatever arrives at the sign-in.
public sealed class HashingTurns(int most) : IDisposable
{
    private readonly SemaphoreSlim _turns = new(most, most);

    // Half the processors, and never none.
    public static HashingTurns OfThisComputer { get; } = new(Math.Max(1, Environment.ProcessorCount / 2));

    public async Task<T> RunAsync<T>(Func<T> check, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(check);
        await _turns.WaitAsync(ct);
        try
        {
            return check();
        }
        finally
        {
            _turns.Release();
        }
    }

    public void Dispose() => _turns.Dispose();
}
