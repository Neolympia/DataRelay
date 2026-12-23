using DataRelay.Engine.Configuration;
using DataRelay.Engine.Secrets;
using Xunit;

namespace DataRelay.Engine.Tests.Configuration;

public sealed class StationSetTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("datarelay-stations-").FullName;
    private readonly string _keys = Directory.CreateTempSubdirectory("datarelay-stations-keys-").FullName;

    // What was applied is loaded as one station per .sealed file, in file-name
    // order, whatever else its folder holds, and each station remembers its
    // file. A station that forgot it would break the report of a problem found
    // later.
    [Fact]
    public async Task Load_Directory_LoadsEverySealedFile()
    {
        Put("a", "Line1");
        Put("b", "Line2");
        await File.WriteAllTextAsync(Path.Combine(Online, "notes.txt"), "ignored", TestContext.Current.CancellationToken);

        StationSet set = StationSet.Load(_directory, Seal, TestCatalog.Instance);

        Assert.Empty(set.Errors);
        Assert.Equal(["Line1", "Line2"], set.Stations.Select(station => station.Name));
        Assert.EndsWith("b.sealed", set.FileOf(set.Stations[1]), StringComparison.Ordinal);
    }

    // Neither file can be trusted to be the station meant, so neither runs,
    // and each says which other file it clashes with.
    [Fact]
    public void Load_TwoFilesWithTheSameStationName_LeavesBothOut()
    {
        Put("a", "Line1");
        Put("b", "line1");
        Put("c", "Line3");

        StationSet set = StationSet.Load(_directory, Seal, TestCatalog.Instance);

        Assert.Equal("Line3", Assert.Single(set.Stations).Name);
        Assert.Equal(2, set.Errors.Count(error => error.Error.Path == "Name"));
        Assert.Contains(set.Errors, error => error.File.EndsWith("a.sealed", StringComparison.Ordinal) && error.Error.Message.Contains("b.sealed", StringComparison.Ordinal));
    }

    // One broken file must not take the plant down: the others load.
    [Fact]
    public void Load_BrokenFile_IsReportedAndTheRestLoads()
    {
        Put("good", "Line1");
        SealedStations.Write(_directory, _keys, "bad", "{ nope");

        StationSet set = StationSet.Load(_directory, Seal, TestCatalog.Instance);

        Assert.NotEmpty(set.Errors);
        StationLoadError error = Assert.Single(set.Errors);
        Assert.EndsWith("bad.sealed", error.File, StringComparison.Ordinal);
        Assert.Equal("Line1", Assert.Single(set.Stations).Name);
    }

    // A sealed file that will not open, here because its content is not what
    // any key sealed, is reported as unreadable, naming the file and why
    // among its values for the page's sentence, and the others still load: a
    // damaged file must not stop a plant, nor pass as a valid station.
    [Fact]
    public async Task Load_SealedFileThatWillNotOpen_IsReportedAndTheRestLoads()
    {
        Put("good", "Line1");
        await File.WriteAllBytesAsync(Path.Combine(Online, "damaged.sealed"), [1, 2, 3], TestContext.Current.CancellationToken);

        StationSet set = StationSet.Load(_directory, Seal, TestCatalog.Instance);

        StationLoadError error = Assert.Single(set.Errors);
        Assert.EndsWith("damaged.sealed", error.File, StringComparison.Ordinal);
        Assert.Equal(StationCodes.FileUnreadable, error.Error.Code);
        Assert.Equal(error.File, error.Error.Values!["file"]);
        Assert.NotEmpty(Assert.IsType<string>(error.Error.Values["detail"]));
        Assert.Equal("Line1", Assert.Single(set.Stations).Name);
    }

    // A file saved and never applied does not run, and is no problem of the
    // start's: tried with a sound one and a broken one. Risk: a restart
    // running a draft nobody applied.
    [Fact]
    public void Load_FilesOnlySaved_AreNotRead()
    {
        Put("applied", "Line1");
        SealedFolder saved = StationFile.SealedIn(_directory, Seal);
        saved.Write("draft", System.Text.Encoding.UTF8.GetBytes(TestStation.Json("Line2")));
        saved.Write("broken", "{ nope"u8.ToArray());

        StationSet set = StationSet.Load(_directory, Seal, TestCatalog.Instance);

        Assert.Empty(set.Errors);
        Assert.Equal("Line1", Assert.Single(set.Stations).Name);
    }

    // A saved file copied among what was applied does not open there. Risk: a
    // station put on the plant by copying a file, with nobody applying it and
    // nothing in the log.
    [Fact]
    public void Load_ASavedFileCopiedAmongTheApplied_DoesNotRun()
    {
        SealedFolder saved = StationFile.SealedIn(_directory, Seal);
        saved.Write("line", System.Text.Encoding.UTF8.GetBytes(TestStation.Json("Line1")));
        Directory.CreateDirectory(Online);
        File.Copy(saved.PathOf("line"), Path.Combine(Online, "line.sealed"));

        StationSet set = StationSet.Load(_directory, Seal, TestCatalog.Instance);

        Assert.Empty(set.Stations);
        Assert.Equal(StationCodes.FileUnreadable, Assert.Single(set.Errors).Error.Code);
    }

    // A station that runs is sealed for the purpose "online station" in the
    // folder "online", both written here as literals and not through the
    // engine's folder. Risk: a change of either word leaving a plant stopped
    // after an update, unseen by tests that seal and open through the same code.
    [Fact]
    public void Load_AFileSealedForWhatRuns_Opens()
    {
        new SealedFolder(Path.Combine(_directory, "online"), "online station", Seal).Write("line", System.Text.Encoding.UTF8.GetBytes(TestStation.Json("Line1")));

        Assert.Equal("Line1", Assert.Single(StationSet.Load(_directory, Seal, TestCatalog.Instance).Stations).Name);
    }

    // A sealed file is tied to the key and to its name: tried with one byte altered,
    // a file renamed, and a key that is another's. Each is reported and none runs.
    // A file an attacker edited, or swapped with another station's, running as if
    // nothing had happened is what the encryption is there to prevent.
    [Fact]
    public async Task Load_SealedFileAlteredRenamedOrUnderAnotherKey_DoesNotRun()
    {
        Put("altered", "Line1");
        Put("before", "Line2");
        Put("foreign", "Line3");
        Put("sound", "Line4");

        string altered = Path.Combine(Online, "altered.sealed");
        byte[] content = await File.ReadAllBytesAsync(altered, TestContext.Current.CancellationToken);
        content[^1] ^= 1;
        await File.WriteAllBytesAsync(altered, content, TestContext.Current.CancellationToken);
        File.Move(Path.Combine(Online, "before.sealed"), Path.Combine(Online, "after.sealed"));

        string otherKeys = Directory.CreateTempSubdirectory("datarelay-stations-other-").FullName;
        try
        {
            string foreign = SealedStations.Write(otherKeys, otherKeys, "foreign", TestStation.Json());
            File.Copy(foreign, Path.Combine(Online, "foreign.sealed"), overwrite: true);
        }
        finally
        {
            Directory.Delete(otherKeys, recursive: true);
        }

        StationSet set = StationSet.Load(_directory, Seal, TestCatalog.Instance);

        Assert.Equal(["after.sealed", "altered.sealed", "foreign.sealed"], set.Errors.Select(error => Path.GetFileName(error.File)).Order(StringComparer.Ordinal));
        Assert.All(set.Errors, error => Assert.Equal(StationCodes.FileUnreadable, error.Error.Code));
        Assert.Equal("Line4", Assert.Single(set.Stations).Name);
    }

    // A station left in clear beside the sealed ones is never read, whatever it
    // holds, and is reported by name, while the others start. Running it would be a
    // way round the encryption; ignoring it in silence would make a station vanish
    // for whoever put it there.
    [Fact]
    public async Task Load_PlainFile_IsReportedAndNotRead()
    {
        Put("sound", "Line1");
        await File.WriteAllTextAsync(Path.Combine(_directory, "plain.json"), TestStation.Json(), TestContext.Current.CancellationToken);

        StationSet set = StationSet.Load(_directory, Seal, TestCatalog.Instance);

        StationLoadError error = Assert.Single(set.Errors);
        Assert.Equal(StationCodes.FileInClear, error.Error.Code);
        Assert.Contains("plain.json", error.Error.Message, StringComparison.Ordinal);
        Assert.Equal("Line1", Assert.Single(set.Stations).Name);
    }

    // An empty configuration directory is a plant with nothing configured
    // yet, not an error: it starts, with no station and nothing to report.
    [Fact]
    public void Load_EmptyDirectory_IsAPlantWithNothingYet()
    {
        StationSet set = StationSet.Load(_directory, Seal, TestCatalog.Instance);

        Assert.Empty(set.Errors);
        Assert.Empty(set.Stations);
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
        Directory.Delete(_keys, recursive: true);
    }

    private string Online => StationFile.OnlineIn(_directory);

    private DataSeal Seal => SealedStations.SealFor(_keys, _directory);

    private void Put(string id, string stationName) =>
        SealedStations.Write(_directory, _keys, id, TestStation.Json(stationName));
}
