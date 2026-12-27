using DataRelay.WebStudio.Common;
using Xunit;

namespace DataRelay.WebStudio.Tests.Common;

public sealed class PrivateFileTest
{
    // A file read by another program just then is replaced as soon as it lets
    // go. Risk: a start that fails, and the stations with it, because a command
    // was reading where DataRelay answers.
    [Fact]
    public async Task AFileReadByAnother_IsReplacedOnceItLetsGo()
    {
        Assert.SkipWhen(!OperatingSystem.IsWindows(), "Elsewhere a file is replaced whoever has it open.");
        string file = Path.Combine(Path.GetTempPath(), $"DataRelayPrivateFile{Guid.NewGuid():N}");
        await File.WriteAllTextAsync(file, "before", TestContext.Current.CancellationToken);
        try
        {
            var reader = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            Task saving = Task.Run(() => PrivateFile.Replace(file, stream => stream.Write("after"u8)), TestContext.Current.CancellationToken);
            await Task.Delay(TimeSpan.FromMilliseconds(200), TestContext.Current.CancellationToken);
            await reader.DisposeAsync();
            await saving;

            Assert.Equal("after", await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken));
        }
        finally
        {
            File.Delete(file);
        }
    }
}
