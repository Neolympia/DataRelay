namespace DataRelay.WebStudio.Common;

// A piece of work costing seconds of key derivation: one runs at a time, and
// another asked meanwhile is turned away rather than queued.
public sealed class OneAtATime : IDisposable
{
    private readonly SemaphoreSlim _turn = new(1, 1);

    public void Dispose() => _turn.Dispose();

    // Null when the work is under way already.
    public IDisposable? TryTake() => _turn.Wait(0) ? new Turn(_turn) : null;

    private sealed class Turn(SemaphoreSlim turn) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                turn.Release();
            }
        }
    }
}
