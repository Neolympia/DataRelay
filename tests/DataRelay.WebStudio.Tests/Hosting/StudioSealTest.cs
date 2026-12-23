using DataRelay.Engine.Configuration;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.AuditCopy;
using DataRelay.WebStudio.Hosting;
using DataRelay.WebStudio.Snapshot;
using DataRelay.WebStudio.Stations;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

public sealed class StudioSealTest : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("datarelay-seal-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    // With the key gone, a sealed file in any folder the studio keeps one in
    // makes the key unreadable rather than absent, so no new key is made over
    // it: tried with one file each in the data folder, the audit copy's, the
    // snapshot's, that of the stations applied, that of their versions and
    // that of who saved and approved each. A folder left out would let the
    // next save make a key with nobody having asked, losing that file for
    // good.
    [Theory]
    [InlineData("data")]
    [InlineData("audit copy")]
    [InlineData("snapshot")]
    [InlineData("online")]
    [InlineData("versions")]
    [InlineData("drafts")]
    public void ASealedFileInAnyStudioFolder_KeepsALostKeyFromBeingRemade(string where)
    {
        string folder = where switch
        {
            "data" => _root,
            "audit copy" => AuditCopySetup.DirectoryIn(_root),
            "online" => StationFile.OnlineIn(Path.Combine(_root, "stations")),
            "versions" => VersionFolder.DirectoryIn(_root),
            "drafts" => DraftFolder.DirectoryIn(_root),
            _ => SnapshotPlace.FolderIn(_root),
        };
        string secrets = Path.Combine(_root, "secrets");
        new SealedFolder(folder, "test", Seal(secrets)).Write("kept", [1]);
        File.Delete(Path.Combine(secrets, "data.key"));

        Assert.Equal(DataKeyState.Unreadable, Seal(secrets).KeyState);
    }

    private DataSeal Seal(string secrets) => StudioSeal.Of(Path.Combine(_root, "stations"), secrets, _root, new PlainKeyKeeper());
}
