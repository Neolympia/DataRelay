namespace DataRelay.WebStudio.FirstStart;

// A restore at the first start is put in place by the start that follows,
// before anything reads the data folder; this one stops so that it comes at
// once. The process then ends with an exit code of its own
// (ExitCode.StartAgain), which a service manager restarts, as it does any
// code but the refusal's, once the studio has stopped.
public sealed class StartAgain(IHostApplicationLifetime lifetime)
{
    private int _asked;

    public bool Asked => Volatile.Read(ref _asked) == 1;

    public void Ask()
    {
        if (Interlocked.Exchange(ref _asked, 1) == 1)
        {
            return;
        }

        lifetime.StopApplication();
    }
}
