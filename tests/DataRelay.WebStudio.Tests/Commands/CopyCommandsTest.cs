using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Commands;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Snapshot;
using DataRelay.WebStudio.Tests.Hosting;
using Xunit;
using static DataRelay.WebStudio.Tests.Commands.CommandRun;

namespace DataRelay.WebStudio.Tests.Commands;

// The terminal's commands for the copies of an installation, the snapshot
// and the key copy, against the real studio over its local channel.
public sealed class CopyCommandsTest : IDisposable
{
    private const string CopyPassword = "Forno linea 3: pressa ferma!";

    private readonly string _folder = Directory.CreateTempSubdirectory("datarelay-copies-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string[] SignIn => ["--account", StudioHost.AdminName];

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // A snapshot and a key copy are written into new private files, their
    // passwords asked twice without echo, and the status of each, which said
    // none was made and that a new one is due, then names the copy made and no
    // longer says one is due (neither a snapshot, a key copy, nor the key copy
    // a snapshot needs beside it); the snapshot imported back is put aside for
    // the next start, its password asked only because the file has one, and
    // cancel discards it. A password asked once lets a slip of the finger lock
    // a copy for good; one asked of a file that has none is typed for nothing.
    // A status that did not say a copy is due would leave an installation
    // without the copy that restores it, unnoticed.
    [Fact]
    public async Task Copies_AreWrittenPrivate_AndTheSnapshotPutAsideThenDiscarded()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        await host.AdminAsync();
        string snapshot = Path.Combine(_folder, "plant.drsnap");
        string copy = Path.Combine(_folder, "plant.drkey");
        Run before = await RunAsync(host, ["snapshot", "status", .. SignIn], StudioHost.AdminPassword);
        Run copyBefore = await RunAsync(host, ["key-copy", "status", .. SignIn], StudioHost.AdminPassword);

        Run snapshotMade = await RunAsync(host, ["snapshot", "export", snapshot, .. SignIn], StudioHost.AdminPassword, CopyPassword, CopyPassword);
        Run copyMade = await RunAsync(host, ["key-copy", "export", copy, .. SignIn], StudioHost.AdminPassword, CopyPassword, CopyPassword);
        Run snapshotStatus = await RunAsync(host, ["snapshot", "status", .. SignIn], StudioHost.AdminPassword);
        Run copyStatus = await RunAsync(host, ["key-copy", "status", .. SignIn], StudioHost.AdminPassword);
        Run imported = await RunAsync(host, ["snapshot", "import", snapshot, .. SignIn], StudioHost.AdminPassword, CopyPassword);
        bool pending = host.Service<InstallationSnapshot>().IsPending;
        Run cancelled = await RunAsync(host, ["snapshot", "cancel", .. SignIn], StudioHost.AdminPassword);

        Assert.All(new[] { snapshotMade, copyMade, snapshotStatus, copyStatus, imported, cancelled }, run => Assert.True(run.Exit == ExitCode.Done, run.Error));
        Assert.Equal((3, 3, 2), (snapshotMade.Asked, copyMade.Asked, imported.Asked));
        Assert.All(new[] { snapshot, copy }, file => Assert.Null(KeyFile.WhoElseReads(file)));
        Assert.Contains("never made here", before.Out, StringComparison.Ordinal);
        Assert.DoesNotContain("never made here", snapshotStatus.Out, StringComparison.Ordinal);
        Assert.DoesNotContain("never made here", copyStatus.Out, StringComparison.Ordinal);
        Assert.Contains("; a new one is due.", before.Out, StringComparison.Ordinal);
        Assert.Contains("A key copy is due", before.Out, StringComparison.Ordinal);
        Assert.Contains("; a new one is due, since none holds the key in use.", copyBefore.Out, StringComparison.Ordinal);
        Assert.DoesNotContain("due", snapshotStatus.Out, StringComparison.Ordinal);
        Assert.DoesNotContain("due", copyStatus.Out, StringComparison.Ordinal);
        Assert.True(pending);
        Assert.False(host.Service<InstallationSnapshot>().IsPending);
    }

    // A snapshot under no password is asked for none, on export with
    // --no-password and on import; the two passwords of a new copy that
    // differ, and one the route refuses, write nothing and leave no file. A
    // file left from a copy that was never made would be taken for one.
    [Fact]
    public async Task ACopyNotMade_LeavesNoFile()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        await host.AdminAsync();
        string open = Path.Combine(_folder, "open.drsnap");
        string differ = Path.Combine(_folder, "differ.drkey");
        string weak = Path.Combine(_folder, "weak.drkey");

        Run noPassword = await RunAsync(host, ["snapshot", "export", open, "--no-password", .. SignIn], StudioHost.AdminPassword);
        Run imported = await RunAsync(host, ["snapshot", "import", open, .. SignIn], StudioHost.AdminPassword);
        Run differing = await RunAsync(host, ["key-copy", "export", differ, .. SignIn], StudioHost.AdminPassword, CopyPassword, CopyPassword + "!");
        Run refused = await RunAsync(host, ["key-copy", "export", weak, .. SignIn], StudioHost.AdminPassword, "short", "short");

        Assert.Equal((ExitCode.Done, 1), (noPassword.Exit, noPassword.Asked));
        Assert.Equal((ExitCode.Done, 1), (imported.Exit, imported.Asked));
        Assert.Equal(ExitCode.Refused, differing.Exit);
        Assert.Equal(ExitCode.Declined, refused.Exit);
        Assert.False(File.Exists(differ));
        Assert.False(File.Exists(weak));
    }

    // A file already at the path a copy is written to is refused and left as
    // it was, and nothing is asked of DataRelay; a file to import that is not
    // there is refused before any password is asked. Written over, the file
    // may have been the only copy of something; a password typed for a file
    // that is not there is typed for nothing.
    [Fact]
    public async Task TheFiles_AreCheckedBeforeAnythingIsAsked()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        await host.AdminAsync();
        string there = Path.Combine(_folder, "there.drkey");
        await File.WriteAllTextAsync(there, "the only copy", Ct);

        Run overwrite = await RunAsync(host, ["key-copy", "export", there, .. SignIn], StudioHost.AdminPassword, CopyPassword, CopyPassword);
        Run missing = await RunAsync(host, ["snapshot", "import", Path.Combine(_folder, "missing.drsnap"), .. SignIn], StudioHost.AdminPassword);

        Assert.Equal((ExitCode.Refused, 1), (overwrite.Exit, overwrite.Asked));
        Assert.Equal("the only copy", await File.ReadAllTextAsync(there, Ct));
        Assert.DoesNotContain(await host.Audit.FindAsync(new AuditQuery(), Ct), entry => entry.Action == AuditAction.KeyCopyExported);
        Assert.Equal((ExitCode.Refused, 0), (missing.Exit, missing.Asked));
    }

    // While the key opens, key-copy restore and start-over say there is
    // nothing to put back or start over from, asking nothing: their routes
    // are served only while the key is locked or will not open.
    [Fact]
    public async Task WhileTheKeyOpens_NothingIsPutBack()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        string copy = Path.Combine(_folder, "plant.drkey");
        await File.WriteAllBytesAsync(copy, [1, 2, 3], Ct);

        Run restore = await RunAsync(host, ["key-copy", "restore", copy]);
        Run startOver = await RunAsync(host, ["start-over"]);

        Assert.Equal((ExitCode.Declined, 0), (restore.Exit, restore.Asked));
        Assert.Equal((ExitCode.Declined, 0), (startOver.Exit, startOver.Asked));
        Assert.Contains("nothing to put back", restore.Error, StringComparison.Ordinal);
    }

    // While the key opens, start-over says in its own words that the key opens
    // and there is nothing to start over from, with the exit code of a refusal
    // by DataRelay, and sends no request: the route's own answer would send
    // whoever reads it to restart DataRelay, which is not what is needed.
    [Fact]
    public async Task WhileTheKeyOpens_StartOverSaysItOpens()
    {
        await using StudioHost host = await StudioHost.StartAsync();

        Run startOver = await RunAsync(host, ["start-over"]);

        Assert.Equal(ExitCode.Declined, startOver.Exit);
        Assert.Contains("data key opens, so there is nothing to start over from", startOver.Error, StringComparison.Ordinal);
    }

    // At a first start, setup restore brings an installation back from its
    // snapshot and key copy, the copy's password asked and then the
    // snapshot's because it has one: the copy's key takes the place of the
    // one made here and the snapshot waits for the start DataRelay stops
    // for. Without it a new computer could be brought back only from a
    // browser.
    [Fact]
    public async Task SetupRestore_BringsAnInstallationBack()
    {
        await using StudioHost source = await StudioHost.StartAsync();
        await source.AdminAsync();
        string snapshot = Path.Combine(_folder, "plant.drsnap");
        string copy = Path.Combine(_folder, "plant.drkey");
        Assert.Equal(ExitCode.Done, (await RunAsync(source, ["snapshot", "export", snapshot, .. SignIn], StudioHost.AdminPassword, CopyPassword, CopyPassword)).Exit);
        Assert.Equal(ExitCode.Done, (await RunAsync(source, ["key-copy", "export", copy, .. SignIn], StudioHost.AdminPassword, CopyPassword, CopyPassword)).Exit);
        await using StudioHost target = await StudioHost.StartAsync();

        Run restored = await RunAsync(target, ["setup", "restore", snapshot, copy], CopyPassword, CopyPassword);

        Assert.True(restored.Exit == ExitCode.Done, restored.Error);
        Assert.Equal(2, restored.Asked);
        Assert.Contains("exit code 3", restored.Out, StringComparison.Ordinal);
        Assert.Equal(source.Seal.KeyId, target.Seal.KeyId);
        Assert.True(target.Service<InstallationSnapshot>().IsPending);
    }
}
