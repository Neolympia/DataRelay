using DataRelay.WebStudio.Hosting;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

public sealed class RunningMarkTest : IDisposable
{
    private readonly string _data = Path.Combine(Path.GetTempPath(), "DataRelayRunningMark", Guid.NewGuid().ToString("N"));

    // While a studio holds the mark, a second studio on the same folder is
    // refused; once released, it is taken again. Two processes on one data
    // folder would each extend the audit log's chain from where they think
    // it ends.
    [Fact]
    public void OneStudioAtATime_HoldsTheDataFolder()
    {
        using (RunningMark.TakeForStudio(_data))
        {
            Assert.ThrowsAny<IOException>(() => RunningMark.TakeForStudio(_data));
        }

        using RunningMark again = RunningMark.TakeForStudio(_data);
    }

    // Why the mark could not be taken tells the two likely causes apart: a
    // folder out of reach of the account DataRelay runs as, or another
    // DataRelay holding it. Told the wrong one, a person looks for a studio
    // that does not run, or changes the folder's rights while another runs.
    [Fact]
    public void WhyTheMarkWasNotTaken_TellsTheAccountFromAnotherStudio()
    {
        string account = RunningMark.NotTaken(_data, new UnauthorizedAccessException("denied"));
        string held = RunningMark.NotTaken(_data, new IOException("in use"));

        Assert.Contains("account this runs as", account, StringComparison.Ordinal);
        Assert.DoesNotContain("another DataRelay", account, StringComparison.Ordinal);
        Assert.Contains("another DataRelay", held, StringComparison.Ordinal);
        Assert.DoesNotContain("account this runs as", held, StringComparison.Ordinal);
    }

    public void Dispose()
    {
        if (Directory.Exists(_data))
        {
            Directory.Delete(_data, recursive: true);
        }
    }
}
