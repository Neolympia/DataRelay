using DataRelay.WebStudio.FirstStart;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace DataRelay.WebStudio.Tests.FirstStart;

public sealed class StartAgainTest
{
    // Asking to start again stops the application, once however many times
    // it is asked, and the asking is remembered: before it nothing is asked
    // and nothing stopped, after the first the application was stopped once,
    // after the second still once. Not stopping would leave a restore waiting
    // for a start that never comes; stopping twice would cut short the stop
    // already going on.
    [Fact]
    public void Asking_StopsTheApplicationOnce_HoweverOftenItIsAsked()
    {
        var lifetime = new CountingLifetime();
        var startAgain = new StartAgain(lifetime);
        Assert.False(startAgain.Asked);
        Assert.Equal(0, lifetime.Stops);

        startAgain.Ask();

        Assert.True(startAgain.Asked);
        Assert.Equal(1, lifetime.Stops);

        startAgain.Ask();

        Assert.True(startAgain.Asked);
        Assert.Equal(1, lifetime.Stops);
    }

    private sealed class CountingLifetime : IHostApplicationLifetime
    {
        public int Stops { get; private set; }

        public CancellationToken ApplicationStarted => CancellationToken.None;

        public CancellationToken ApplicationStopping => CancellationToken.None;

        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication() => Stops++;
    }
}
