using System.Text.RegularExpressions;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Snapshot;
using DataRelay.WebStudio.Tests.Hosting;
using Xunit;

namespace DataRelay.WebStudio.Tests.Snapshot;

public sealed class SnapshotPartTest
{
    // What a snapshot leaves out on purpose, relative to the data folder: the
    // data key; the sessions' keys, closed sessions and sign-in locks; the
    // code to start over; the audit log and its copy's progress; the
    // snapshots' and key copies' own records; what was set aside; the
    // certificates the OPC UA stack rejected or set aside; the local
    // channel's socket.
    private static readonly Regex LeftOut = new(
        @"^(secrets/data\.key|closed-sessions\.sealed|sign-in-(locks|places)\.sealed|start-over-code\.txt|audit-copy/progress\.sealed|(audit|keys|snapshot|key-copy|set-aside|channel|protocols/opcUa/rejected|protocols/opcUa/set-aside)/.+)$",
        RegexOptions.None,
        TimeSpan.FromSeconds(1));

    // Every file a running studio writes in its data folder - with HTTPS on,
    // an account made and signed in - is either taken by a part of the
    // snapshot or one of those left out on purpose. A new kind of file would
    // otherwise be lost at every restore, or brought back without anybody
    // asking whether it should be.
    [Fact]
    public async Task EveryFileAStudioWrites_IsTakenOrLeftOutOnPurpose()
    {
        await using StudioHost host = await StudioHost.StartAsync(https: true);
        await host.AdminAsync();
        IReadOnlyList<SnapshotPart> parts = SnapshotPart.In(host.Data, host.Stations, host.Secrets, host.Protocols, new DataSeal("key", null, host.Data));

        string[] unclassified =
        [
            .. Directory.EnumerateFiles(host.Data, "*", SearchOption.AllDirectories)
                .Where(file => !parts.Any(part => IsIn(part, file)))
                .Select(file => Path.GetRelativePath(host.Data, file).Replace(Path.DirectorySeparatorChar, '/'))
                .Where(path => !LeftOut.IsMatch(path))
        ];

        Assert.Empty(unclassified);
    }

    // Only the protocols' part reaches into subfolders: every other part,
    // the HTTPS certificate's folder included, looks at the files of its own
    // folder. A part that reached further would take, and a restore remove,
    // files the part never meant to hold.
    [Fact]
    public void OnlyTheProtocolsPart_ReachesIntoSubfolders()
    {
        IReadOnlyList<SnapshotPart> parts = SnapshotPart.In("data", "stations", "secrets", "protocols", new DataSeal("key", null));

        Assert.Equal([SnapshotPart.Protocols], parts.Where(part => part.WholeTree).Select(part => part.Name));
    }

    private static bool IsIn(SnapshotPart part, string file)
    {
        string path = Path.GetRelativePath(part.Folder, file);
        return !path.StartsWith("..", StringComparison.Ordinal)
            && (part.WholeTree || !path.Contains(Path.DirectorySeparatorChar, StringComparison.Ordinal))
            && part.Holds(path.Replace(Path.DirectorySeparatorChar, '/'));
    }
}
