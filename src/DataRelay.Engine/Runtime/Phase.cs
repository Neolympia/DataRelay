using System.Diagnostics;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Observability;

namespace DataRelay.Engine.Runtime;

// One phase of a run - a read, a procedure, a write - with its own budget
// on top of the run's cancellation. A budget running out is the phase's own
// error code; anything else cancelled is the run being superseded, and
// passes through as it is.
internal static class Phase
{
    public static async Task<T> RunAsync<T>(
        TimeSpan timeout,
        ErrorCode timeoutCode,
        Func<CancellationToken, Task<T>> phase,
        CancellationToken runCt)
    {
        ArgumentNullException.ThrowIfNull(phase);

        using var budget = new CancellationTokenSource(timeout);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(runCt, budget.Token);
        try
        {
            return await phase(cts.Token);
        }
        catch (OperationCanceledException) when (budget.IsCancellationRequested && !runCt.IsCancellationRequested)
        {
            throw new TransactionException(new TransactionError(timeoutCode, $"Exceeded {timeout.TotalMilliseconds:0} ms."));
        }
    }

    // A phase recorded under its metric once it completes; one that throws
    // is not recorded (see RunMetrics).
    public static async Task<T> MeasuredAsync<T>(
        string transaction,
        string metric,
        int tags,
        TimeSpan timeout,
        ErrorCode timeoutCode,
        Func<CancellationToken, Task<T>> phase,
        CancellationToken runCt)
    {
        long startedAt = Stopwatch.GetTimestamp();
        T result = await RunAsync(timeout, timeoutCode, phase, runCt);
        RunMetrics.Phase(transaction, metric, tags, Stopwatch.GetElapsedTime(startedAt));
        return result;
    }

    public static async Task MeasuredAsync(
        string transaction,
        string metric,
        int tags,
        TimeSpan timeout,
        ErrorCode timeoutCode,
        Func<CancellationToken, Task> phase,
        CancellationToken runCt)
    {
        await MeasuredAsync(transaction, metric, tags, timeout, timeoutCode, async token =>
        {
            await phase(token);
            return true;
        }, runCt);
    }
}
