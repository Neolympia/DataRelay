using DataRelay.WebStudio.Stations;
using Xunit;

namespace DataRelay.WebStudio.Tests.Stations;

public sealed class OnlineFolderTest : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("online").FullName;

    // A station has one online file however its id is spelled, and taking it
    // offline leaves none; said by the files, since on Linux two spellings
    // are two. Risk: a program replaced, or taken offline, that runs again
    // at the next start beside the new one.
    [Fact]
    public void AStationUnderAnotherSpelling_KeepsOneFile()
    {
        OnlineFolder online = TestStationFolder.OnlineIn(_directory);

        online.Keep("Press", "Press", "{}");
        online.Keep("press", "press", "{}");
        int kept = online.Count;
        online.Delete("PRESS");

        Assert.Equal(1, kept);
        Assert.Equal(0, online.Count);
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}
