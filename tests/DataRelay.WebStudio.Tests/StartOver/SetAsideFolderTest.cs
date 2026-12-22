using DataRelay.WebStudio.StartOver;
using Xunit;

namespace DataRelay.WebStudio.Tests.StartOver;

public sealed class SetAsideFolderTest : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("datarelay-set-aside-").FullName;

    // A folder set aside more than 90 days ago is deleted, one set aside
    // exactly 90 days ago stays, and one not named by a time stays whatever its
    // age. Tried with 90 days and a second, 90 days, and a folder called notes.
    // Deleting early loses what a key brought back would still open; deleting
    // a folder DataRelay did not name takes somebody else's files.
    [Fact]
    public void OnlyFoldersSetAsideMoreThanNinetyDaysAgo_AreDropped()
    {
        var clock = new ManualClock();
        var folder = new SetAsideFolder(_root, clock);
        string old = folder.NewPlace();
        Directory.CreateDirectory(old);
        File.WriteAllText(Path.Combine(old, "users.sealed"), "kept");
        clock.Advance(TimeSpan.FromSeconds(1));
        string edge = folder.NewPlace();
        Directory.CreateDirectory(edge);
        string notes = Path.Combine(folder.Location, "notes");
        Directory.CreateDirectory(notes);
        clock.Advance(TimeSpan.FromDays(90));

        Assert.Equal([old], folder.DropExpired());

        Assert.False(Directory.Exists(old));
        Assert.True(Directory.Exists(edge));
        Assert.True(Directory.Exists(notes));
    }

    // With nothing ever set aside there is nothing to drop and no folder is made.
    // A start must not fail, nor leave an empty folder behind, on an installation
    // that never started over.
    [Fact]
    public void NothingSetAside_DropsNothing()
    {
        var folder = new SetAsideFolder(_root, new ManualClock());

        Assert.Empty(folder.DropExpired());
        Assert.False(Directory.Exists(folder.Location));
    }

    // A set-aside folder that cannot be read, here a file where the folder
    // should be, drops nothing and does not throw. Every start drops expired
    // folders, and a service that crashed on it would restart for ever.
    [Fact]
    public void AFolderOutOfReach_DropsNothing()
    {
        var folder = new SetAsideFolder(_root, new ManualClock());
        File.WriteAllText(folder.Location, "in the way");

        Assert.Empty(folder.DropExpired());
    }

    // An expired folder that cannot be deleted now, here one with a file held
    // open by another program, is neither named among those dropped nor the
    // end of the others: it is left for the next start and the rest are
    // dropped. Only Windows refuses to delete an open file, so only there can
    // it be tried. A start that stopped at it would leave every later expired
    // folder, and a failing delete would stop the start itself.
    [Fact]
    public void AnExpiredFolderThatCannotBeDeleted_IsLeftForTheNextStart_AndTheRestGo()
    {
        Assert.SkipWhen(!OperatingSystem.IsWindows(), "Elsewhere an open file can be deleted.");
        var clock = new ManualClock();
        var folder = new SetAsideFolder(_root, clock);
        string held = folder.NewPlace();
        Directory.CreateDirectory(held);
        string heldFile = Path.Combine(held, "users.sealed");
        File.WriteAllText(heldFile, "held");
        clock.Advance(TimeSpan.FromSeconds(1));
        string free = folder.NewPlace();
        Directory.CreateDirectory(free);
        clock.Advance(KeptFor());

        IReadOnlyList<string> dropped;
        using (new FileStream(heldFile, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            dropped = folder.DropExpired();
        }

        Assert.DoesNotContain(held, dropped);
        Assert.True(Directory.Exists(held));
        Assert.Equal([free], dropped);
    }

    private static TimeSpan KeptFor() => SetAsideFolder.KeptFor + TimeSpan.FromSeconds(2);

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
