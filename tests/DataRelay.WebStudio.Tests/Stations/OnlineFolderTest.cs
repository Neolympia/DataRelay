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

    // A station applied under another spelling of its id is written over the
    // file it runs from, on a system where the two spellings would be two
    // files. Risk: the old file taken away first and a full disk then refusing
    // the new one, which leaves a running station out of the next start.
    [Fact]
    public void AnotherSpelling_IsWrittenOverTheFileThereIs()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "On Windows the two spellings are one file.");
        OnlineFolder online = TestStationFolder.OnlineIn(_directory);
        online.Keep("Press", "Press", "{}");
        string[] before = [.. Directory.EnumerateFiles(_directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)];

        online.Keep("press", "press", """{"name":"Press"}""");

        Assert.Equal(before, Directory.EnumerateFiles(_directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal));
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}
