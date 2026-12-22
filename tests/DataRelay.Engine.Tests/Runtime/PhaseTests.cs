using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Runtime;
using Xunit;

namespace DataRelay.Engine.Tests.Runtime;

// One phase of a run under its own budget.
public sealed class PhaseTests
{
    // A phase that runs past its budget is the phase's own error, with its
    // code; one cancelled because the run was superseded is not, even when
    // its budget had run out by then: it passes through as the cancellation
    // it is. Tried with a phase that outlasts a budget of 50 ms, once left
    // alone and once with the run cancelled after the budget ran out. Risk: a
    // superseded run reported to the PLC as a timeout it did not have, so
    // that the integrator looks for a slow procedure that was never slow.
    [Fact]
    public async Task ABudgetThatRanOut_IsATimeout_UnlessTheRunWasCancelled()
    {
        using var run = new CancellationTokenSource();

        TransactionException late = await Assert.ThrowsAsync<TransactionException>(() =>
            Phase.RunAsync(TimeSpan.FromMilliseconds(50), ErrorCode.ReadTimeout, async token =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return true;
            }, CancellationToken.None));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Phase.RunAsync(TimeSpan.FromMilliseconds(50), ErrorCode.ReadTimeout, async token =>
            {
                await Task.Delay(300, TestContext.Current.CancellationToken);
                await run.CancelAsync();
                token.ThrowIfCancellationRequested();
                return true;
            }, run.Token));

        Assert.Equal(ErrorCode.ReadTimeout, late.Error.Code);
    }
}
