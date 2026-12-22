using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

// Alone, because it moves the process's current directory, which every
// other test running at the same time would see.
[CollectionDefinition(nameof(ContentRootTest), DisableParallelization = true)]
[Collection(nameof(ContentRootTest))]
public sealed class ContentRootTest
{
    // The studio looks for its page next to the executable, whatever
    // directory the process was started from. A service starts in a
    // directory that is not DataRelay's, and the page would not be found.
    [Fact]
    public async Task ThePage_IsLookedForNextToTheExecutable()
    {
        string startedFrom = Environment.CurrentDirectory;
        DirectoryInfo elsewhere = Directory.CreateTempSubdirectory("datarelay-cwd-");
        Environment.CurrentDirectory = elsewhere.FullName;
        try
        {
            await using StudioHost host = await StudioHost.StartAsync();

            Assert.Equal(
                Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory),
                Path.TrimEndingDirectorySeparator(host.ContentRoot));
        }
        finally
        {
            Environment.CurrentDirectory = startedFrom;
            elsewhere.Delete(recursive: true);
        }
    }
}
