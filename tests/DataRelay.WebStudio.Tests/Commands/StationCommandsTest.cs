using System.Runtime.Versioning;
using System.Text;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Tests.Hosting;
using Xunit;
using static DataRelay.WebStudio.Tests.Commands.CommandRun;
using StationFile = DataRelay.Testing.TestStation;

namespace DataRelay.WebStudio.Tests.Commands;

// The terminal's commands for stations and their PLCs, against the real
// studio over its local channel.
public sealed class StationCommandsTest : IDisposable
{
    private const string Integrator = "Ivo";
    private const string Password = "Ivo's long enough secret";
    private const string Connection = "sql01;Plant;dr;secret";

    private readonly string _incoming = Directory.CreateTempSubdirectory("datarelay-incoming-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_incoming, recursive: true);

    // Every station file of a folder is saved under its file's name, as the
    // page saves a station, and deleted once kept; a station already kept
    // under that name is replaced. Kept beside its sealed copy, the plant's
    // configuration would stay readable by anyone; refused over a station
    // already there, an import could never bring a corrected file in.
    [Fact]
    public async Task StationFiles_AreSavedUnderTheirNames_ReplacingWhatWasThere_AndDeleted()
    {
        await using StudioHost host = await IntegratorAsync();
        host.SealStation("line1", StationFile.Json("Old"));
        await File.WriteAllTextAsync(Path.Combine(_incoming, "line1.json"), StationFile.Json("Line1"), Ct);
        await File.WriteAllTextAsync(Path.Combine(_incoming, "line2.json"), StationFile.Json("Line2"), Ct);

        Run imported = await RunAsync(host, ["stations", "import", _incoming, "--account", Integrator], Password);
        Run shown = await RunAsync(host, ["stations", "show", "line1", "--account", Integrator], Password);
        Run listed = await RunAsync(host, ["stations", "list", "--account", Integrator], Password);

        Assert.True(imported.Exit == ExitCode.Done, imported.Error);
        Assert.Empty(Directory.GetFiles(_incoming));
        Assert.Contains("\"name\": \"Line1\"", shown.Out, StringComparison.Ordinal);
        Assert.Contains("line2  Line2", listed.Out, StringComparison.Ordinal);
    }

    // The UTF-8 byte order mark some editors write is not part of the
    // station: the file comes in without it. Refused, a file saved from
    // Notepad would look like no station at all.
    [Fact]
    public async Task AByteOrderMark_IsDropped()
    {
        await using StudioHost host = await IntegratorAsync();
        string file = Path.Combine(_incoming, "line1.json");
        await File.WriteAllTextAsync(file, StationFile.Json(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), Ct);

        Run imported = await RunAsync(host, ["stations", "import", file, "--account", Integrator], Password);

        Assert.True(imported.Exit == ExitCode.Done, imported.Error);
        Assert.False(File.Exists(file));
    }

    // What is refused stays exactly as it was, while the others come in, and
    // the exit code says something was refused; tried with text that is not
    // JSON, bytes that are not UTF-8 and a name that cannot be a station's,
    // which the route refuses. Losing a refused original, or a name altered on
    // the way in, could not be undone.
    [Fact]
    public async Task WhatIsRefused_StaysAsItWas_WhileTheOthersComeIn()
    {
        await using StudioHost host = await IntegratorAsync();
        Dictionary<string, byte[]> refused = new()
        {
            ["broken.json"] = "{ not json"u8.ToArray(),
            ["latin.json"] = [0x7B, 0x22, 0x6E, 0xE9, 0x22, 0x7D],
            ["bad name!.json"] = Encoding.UTF8.GetBytes(StationFile.Json("Bad")),
        };
        foreach ((string name, byte[] content) in refused)
        {
            await File.WriteAllBytesAsync(Path.Combine(_incoming, name), content, Ct);
        }

        await File.WriteAllTextAsync(Path.Combine(_incoming, "line1.json"), StationFile.Json(), Ct);

        Run imported = await RunAsync(host, ["stations", "import", _incoming, "--account", Integrator], Password);

        Assert.NotEqual(ExitCode.Done, imported.Exit);
        Assert.False(File.Exists(Path.Combine(_incoming, "line1.json")));
        foreach ((string name, byte[] content) in refused)
        {
            Assert.Equal(content, await File.ReadAllBytesAsync(Path.Combine(_incoming, name), Ct));
            Assert.Contains(name, imported.Error, StringComparison.Ordinal);
        }
    }

    // Only the files that were in the folder when the command began are read
    // and deleted: a link put in the folder's place while the password is
    // asked leads to nothing, and what it points at stays as it was. Risk: an
    // administrator importing from a folder another account controls, and the
    // command taking in and deleting the files that account chose.
    [Fact]
    public async Task AFolderReplacedWhileThePasswordIsAsked_BringsNothingIn()
    {
        await using StudioHost host = await IntegratorAsync();
        string given = Directory.CreateDirectory(Path.Combine(_incoming, "given")).FullName;
        string victims = Directory.CreateDirectory(Path.Combine(_incoming, "victims")).FullName;
        await File.WriteAllTextAsync(Path.Combine(given, "line1.json"), StationFile.Json("Line1"), Ct);
        await File.WriteAllTextAsync(Path.Combine(victims, "line1.json"), StationFile.Json("Somebody's"), Ct);

        Run imported = await RunAsync(host.Channel.Address, ["stations", "import", given, "--account", Integrator], _ =>
        {
            Directory.Delete(given, recursive: true);
            FolderLink.Make(given, victims);
            return new Secret(Password);
        }, Ct);
        Directory.Delete(given);

        Assert.Equal(ExitCode.Refused, imported.Exit);
        Assert.Contains("replaced meanwhile", imported.Error, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(victims, "line1.json")));
        Assert.False(File.Exists(Path.Combine(host.Stations, "line1.sealed")));
    }

    // An original that cannot be deleted is said aloud, with a failing exit
    // code and the station kept: tried with a file the system refuses to
    // delete. It is still readable by anybody, so a quiet success would leave
    // the station in clear.
    [Fact]
    public async Task AnOriginalThatCannotBeDeleted_IsReported()
    {
        await using StudioHost host = await IntegratorAsync();
        string file = Path.Combine(_incoming, "line1.json");
        await File.WriteAllTextAsync(file, StationFile.Json(), Ct);
        UnixFileMode? mode = null;
        if (OperatingSystem.IsWindows())
        {
            File.SetAttributes(file, FileAttributes.ReadOnly);
        }
        else
        {
            mode = File.GetUnixFileMode(_incoming);
            File.SetUnixFileMode(_incoming, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        }

        try
        {
            Run imported = await RunAsync(host, ["stations", "import", file, "--account", Integrator], Password);

            Assert.Equal(ExitCode.Fault, imported.Exit);
            Assert.Contains("could not be deleted", imported.Error, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(host.Stations, "line1.sealed")));
        }
        finally
        {
            if (OperatingSystem.IsWindows())
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }
            else
            {
                File.SetUnixFileMode(_incoming, mode!.Value);
            }
        }
    }

    // A station whose name another station already uses is saved, as the page
    // saves it, and reported, with DataRelay's refusal code: both would stay
    // out at the next start, so a script must not take the import for done.
    [Fact]
    public async Task ANameAlreadyUsed_IsSaved_ButFailsTheImport()
    {
        await using StudioHost host = await IntegratorAsync();
        host.SealStation("line1", StationFile.Json("Line1"));
        await File.WriteAllTextAsync(Path.Combine(_incoming, "copy.json"), StationFile.Json("Line1"), Ct);

        Run imported = await RunAsync(host, ["stations", "import", _incoming, "--account", Integrator], Password);

        Assert.Equal(ExitCode.Declined, imported.Exit);
        Assert.Contains("also used by line1", imported.Out, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(host.Stations, "copy.sealed")));
    }

    // A folder the account cannot list is refused with a message and exit
    // code 2, before anything is asked, like a wrong path. Left to the
    // runtime it ends the command with an unhandled exception and its stack
    // trace, which is what a folder mounted into a container under another
    // owner would show.
    [Fact]
    [SupportedOSPlatform("linux")]
    public async Task AFolderThatCannotBeListed_IsRefused_NotACrash()
    {
        Assert.SkipWhen(!OperatingSystem.IsLinux() || Environment.UserName == "root", "File modes do not keep the owner out here.");
        await using StudioHost host = await IntegratorAsync();
        UnixFileMode mode = File.GetUnixFileMode(_incoming);
        File.SetUnixFileMode(_incoming, UnixFileMode.None);
        try
        {
            Run imported = await RunAsync(host, ["stations", "import", _incoming, "--account", Integrator], Password);

            Assert.Equal((ExitCode.Refused, 0), (imported.Exit, imported.Asked));
            Assert.Contains("cannot be read", imported.Error, StringComparison.Ordinal);
        }
        finally
        {
            File.SetUnixFileMode(_incoming, mode);
        }
    }

    // A folder with nothing to bring in, or a path that is neither a file nor
    // a folder, is refused before anything is asked: the likely cause is a
    // wrong path, which a success would hide, and a password typed for
    // nothing teaches people to type it carelessly.
    [Fact]
    public async Task AFolderWithNoStation_OrNoPathAtAll_IsRefused()
    {
        await using StudioHost host = await IntegratorAsync();

        Run empty = await RunAsync(host, ["stations", "import", _incoming, "--account", Integrator], Password);
        Run missing = await RunAsync(host, ["stations", "import", Path.Combine(_incoming, "nowhere.json"), "--account", Integrator], Password);

        Assert.Equal((ExitCode.Refused, 0), (empty.Exit, empty.Asked));
        Assert.Equal((ExitCode.Refused, 0), (missing.Exit, missing.Asked));
    }

    // A station imported, its credential set, is applied with a reason, runs,
    // differs from nothing, and is taken offline; the file stays after it is
    // taken offline and goes when deleted. Without these the terminal could
    // write stations but never put one to work, nor stop one.
    [Fact]
    public async Task AStation_IsApplied_TakenOffline_AndDeleted()
    {
        await using StudioHost host = await IntegratorAsync();
        Run applied = await ImportAndApplyAsync(host);
        Run listed = await RunAsync(host, ["stations", "list", "--account", Integrator], Password);
        Run compared = await RunAsync(host, ["stations", "compare", "line1", "--account", Integrator], Password);
        Run offline = await RunAsync(host, ["stations", "take-offline", "Line1", "--reason", "maintenance", "--account", Integrator], Password);
        Run deleted = await RunAsync(host, ["stations", "delete", "line1", "--reason", "retired", "--account", Integrator], Password);

        Assert.True(applied.Exit == ExitCode.Done, applied.Error);
        Assert.Contains("line1  Line1  test://plc  1 TX  online", listed.Out, StringComparison.Ordinal);
        Assert.Contains("are the same", compared.Out, StringComparison.Ordinal);
        Assert.True(offline.Exit == ExitCode.Done, offline.Error);
        Assert.True(deleted.Exit == ExitCode.Done, deleted.Error);
        Assert.False(File.Exists(Path.Combine(host.Stations, "line1.sealed")));
    }

    // A station whose name holds a slash is taken offline by its name as any
    // other. Risk: a line named "Line 1/2" that runs and that neither the
    // page nor the terminal can stop.
    [Fact]
    public async Task AStationWithASlashInItsName_IsTakenOffline()
    {
        await using StudioHost host = await IntegratorAsync();
        await ImportAndApplyAsync(host);
        host.SealStation("line1", StationFile.Json("Line 1/2"));
        Run applied = await RunAsync(host, ["stations", "apply", "line1", "--stamp", await host.StampOfAsync("line1"), "--reason", "new name", "--account", Integrator], Password);

        Run offline = await RunAsync(host, ["stations", "take-offline", "Line 1/2", "--reason", "maintenance", "--account", Integrator], Password);

        Assert.True(applied.Exit == ExitCode.Done, applied.Error);
        Assert.True(offline.Exit == ExitCode.Done, offline.Error);
    }

    // A station's versions are listed with when, by whom and why, the one that
    // runs marked; one is shown, compared with both sides and gone back to
    // with a reason, and the answers give the number applying made; a number
    // it does not have is refused with the route's words. Risk: with the page
    // out of reach at night, no way back to what worked before.
    [Fact]
    public async Task AStation_GoesBackToAVersion()
    {
        await using StudioHost host = await IntegratorAsync();
        Run applied = await ImportAndApplyAsync(host);
        host.SealStation("line1", StationFile.Json("Line1 renamed"));
        await RunAsync(host, ["stations", "apply", "line1", "--stamp", await host.StampOfAsync("line1"), "--reason", "new name", "--account", Integrator], Password);
        Run compared = await RunAsync(host, ["stations", "versions", "compare", "line1", "1", "--account", Integrator], Password);
        Run shown = await RunAsync(host, ["stations", "versions", "show", "line1", "1", "--account", Integrator], Password);
        Run back = await RunAsync(host, ["stations", "versions", "apply", "line1", "1", "--reason", "scrap", "--account", Integrator], Password);
        Run listed = await RunAsync(host, ["stations", "versions", "list", "line1", "--account", Integrator], Password);
        Run nowhere = await RunAsync(host, ["stations", "versions", "apply", "line1", "9", "--reason", "scrap", "--account", Integrator], Password);

        Assert.Contains("line1 is applied as version 1.", applied.Out, StringComparison.Ordinal);
        Assert.Contains($"    version: \"Line1\"{Environment.NewLine}    online:  \"Line1 renamed\"", compared.Out, StringComparison.Ordinal);
        Assert.Contains("    offline: \"Line1 renamed\"", compared.Out, StringComparison.Ordinal);
        Assert.Contains("\"Line1\"", shown.Out, StringComparison.Ordinal);
        Assert.Contains("line1 is applied as version 3.", back.Out, StringComparison.Ordinal);
        string[] lines = listed.Out.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Matches("^3  .*  Ivo  scrap  from version 1  online$", lines[0]);
        Assert.Matches("^2  .*  Ivo  new name$", lines[1]);
        Assert.Matches("^1  .*  Ivo  commissioning$", lines[2]);
        Assert.Equal(ExitCode.Declined, nowhere.Exit);
        Assert.Contains("has no version 9", nowhere.Error, StringComparison.Ordinal);
    }

    // With four eyes on, turned from the terminal by an owner, a saved file
    // is refused until somebody else approves it with the stamp the
    // comparison shows; the list and the versions say who did. Risk: an
    // installation run from the terminal where nobody could approve, or where
    // an approval is given to a file nobody compared.
    [Fact]
    public async Task ASavedFile_WaitsForASecondPerson()
    {
        await using StudioHost host = await IntegratorAsync();
        await host.SignedInAsync("Olga", Password, Role.Owner);
        await ImportAndApplyAsync(host);
        Run on = await RunAsync(host, ["four-eyes", "on", "--account", "Olga"], Password);
        string file = Path.Combine(_incoming, "line1.json");
        await File.WriteAllTextAsync(file, StationFile.Json("Line1 renamed"), Ct);
        await RunAsync(host, ["stations", "import", file, "--account", Integrator], Password);

        Run alone = await RunAsync(host, ["stations", "apply", "line1", "--stamp", await host.StampOfAsync("line1"), "--reason", "new name", "--account", Integrator], Password);
        Run waiting = await RunAsync(host, ["stations", "list", "--account", Integrator], Password);
        Run compared = await RunAsync(host, ["stations", "compare", "line1", "--account", "Olga"], Password);
        string stamp = compared.Out.Split("stamp: ")[1].Trim();
        Run unseen = await RunAsync(host, ["stations", "approve", "line1", "--account", "Olga"], Password);
        Run own = await RunAsync(host, ["stations", "approve", "line1", "--stamp", stamp, "--account", Integrator], Password);
        Run approved = await RunAsync(host, ["stations", "approve", "line1", "--stamp", stamp, "--account", "Olga"], Password);
        Run listed = await RunAsync(host, ["stations", "list", "--account", Integrator], Password);
        await RunAsync(host, ["stations", "apply", "line1", "--stamp", await host.StampOfAsync("line1"), "--reason", "new name", "--account", Integrator], Password);
        Run versions = await RunAsync(host, ["stations", "versions", "list", "line1", "--account", Integrator], Password);
        Run off = await RunAsync(host, ["four-eyes", "off", "--account", "Olga"], Password);
        Run shown = await RunAsync(host, ["four-eyes", "show", "--account", Integrator], Password);

        Assert.Contains("Four eyes are on", on.Out, StringComparison.Ordinal);
        Assert.Equal(ExitCode.Declined, alone.Exit);
        Assert.Contains("Four eyes are on", alone.Error, StringComparison.Ordinal);
        Assert.Contains("waits for approval", waiting.Out, StringComparison.Ordinal);
        Assert.Equal((ExitCode.Declined, ExitCode.Declined, ExitCode.Done), (unseen.Exit, own.Exit, approved.Exit));
        Assert.Contains("line1 is approved.", approved.Out, StringComparison.Ordinal);
        Assert.Contains("approved by Olga", listed.Out, StringComparison.Ordinal);
        Assert.Matches("^2  .*  Ivo  new name  approved by Olga  online", versions.Out);
        Assert.Contains("Four eyes are off", off.Out, StringComparison.Ordinal);
        Assert.Contains("Four eyes are off", shown.Out, StringComparison.Ordinal);
    }

    // A running station is asked from the terminal to try to reach its PLC
    // again now, by whoever operates the stations, with no reason asked; a
    // name nothing runs under is refused. Risk: a station waiting out its
    // backoff with no way from the terminal to cut it short, or a refusal
    // passed off as done.
    [Fact]
    public async Task AStation_IsAskedToRetry_ByItsRunningName()
    {
        await using StudioHost host = await IntegratorAsync();
        await ImportAndApplyAsync(host);

        Run retried = await RunAsync(host, ["stations", "retry", "Line1", "--account", Integrator], Password);
        Run nowhere = await RunAsync(host, ["stations", "retry", "Line9", "--account", Integrator], Password);

        Assert.True(retried.Exit == ExitCode.Done, retried.Error);
        Assert.Contains("Line1 tries again now.", retried.Out, StringComparison.Ordinal);
        Assert.NotEqual(ExitCode.Done, nowhere.Exit);
    }

    // The list marks a station that runs with "differs from its file" once
    // its saved file is changed, with "file deleted" once the file is gone,
    // and a station with problems with how many it has; a station that runs
    // as its file says, with none, carries none of the three. Risk: a person
    // reading the list would take a station for what its file says when it
    // is not, would not know a station has no file to start again from, and
    // would apply a file with problems unseen. Tried with a station applied
    // and left alone, then its file changed, then deleted, and a new
    // draft, which has problems.
    [Fact]
    public async Task TheList_MarksWhatDiffersFromItsFile_WhatLostItsFile_AndWhatHasProblems()
    {
        await using StudioHost host = await IntegratorAsync();
        await ImportAndApplyAsync(host);
        await RunAsync(host, ["stations", "new", "Line 7", "--endpoint", "plc7", "--controller", "Test", "--account", Integrator], Password);
        async Task<string[]> ListedAsync() =>
            (await RunAsync(host, ["stations", "list", "--account", Integrator], Password)).Out.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

        string[] same = await ListedAsync();
        host.SealStation("line1", StationFile.Json("Line1 renamed"));
        string[] changed = await ListedAsync();
        File.Delete(Path.Combine(host.Stations, "line1.sealed"));
        string[] gone = await ListedAsync();

        Assert.EndsWith("  1 TX  online", Assert.Single(same, line => line.StartsWith("line1", StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.EndsWith("  1 TX  online, differs from its file", Assert.Single(changed, line => line.StartsWith("line1", StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.EndsWith("  1 TX  online  file deleted", Assert.Single(gone, line => line.StartsWith("line1", StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.Matches(@"  offline  [1-9]\d* problem\(s\)$", Assert.Single(same, line => line.StartsWith("line-7", StringComparison.Ordinal)));
        Assert.DoesNotContain("problem", Assert.Single(same, line => line.StartsWith("line1", StringComparison.Ordinal)), StringComparison.Ordinal);
    }

    // A change the route refuses for the station's problems says each one,
    // with its field: a bare status code would leave whoever applies from a
    // terminal guessing what to fix.
    [Fact]
    public async Task AStationThatCannotRun_IsNotApplied_AndItsProblemsAreSaid()
    {
        await using StudioHost host = await IntegratorAsync();
        host.SealStation("line1", StationFile.Json(credential: "Nowhere"));

        Run applied = await RunAsync(host, ["stations", "apply", "line1", "--stamp", await host.StampOfAsync("line1"), "--reason", "commissioning", "--account", Integrator], Password);

        Assert.Equal(ExitCode.Declined, applied.Exit);
        Assert.Contains("DataRelay credentials set Nowhere", applied.Error, StringComparison.Ordinal);
    }

    // The terminal applies the text whose stamp it is given, and asks for the
    // stamp rather than reading it itself, since that would be the stamp of a
    // file nobody looked at. Risk: a script or a hurried hand that puts online
    // what somebody else has just saved.
    [Fact]
    public async Task ApplyingWithoutTheStampOfWhatWasSeen_IsRefused()
    {
        await using StudioHost host = await IntegratorAsync();
        await ImportAndApplyAsync(host);
        string seen = await host.StampOfAsync("line1");
        host.SealStation("line1", StationFile.Json("Line1 renamed"));

        Run without = await RunAsync(host, ["stations", "apply", "line1", "--reason", "new name", "--account", Integrator], Password);
        Run stale = await RunAsync(host, ["stations", "apply", "line1", "--stamp", seen, "--reason", "new name", "--account", Integrator], Password);

        Assert.Equal((ExitCode.Declined, ExitCode.Declined), (without.Exit, stale.Exit));
        Assert.Contains("Say which saved file you mean", without.Error, StringComparison.Ordinal);
        Assert.Contains("has been saved again since you compared it", stale.Error, StringComparison.Ordinal);
    }

    // A new station is saved as a draft under a file name made from its name,
    // with its problems listed; the PLCs of the saved stations are listed.
    // Without them a station could be started only from a file written by
    // hand, and its PLC's id found only on the page.
    [Fact]
    public async Task ANewDraft_IsSaved_AndItsPlcListed()
    {
        await using StudioHost host = await IntegratorAsync();

        Run made = await RunAsync(host, ["stations", "new", "Line 7", "--endpoint", "plc7", "--controller", "Test", "--account", Integrator], Password);
        Run plcs = await RunAsync(host, ["plcs", "list", "--account", Integrator], Password);

        Assert.True(made.Exit == ExitCode.Done, made.Error);
        Assert.Contains("problem:", made.Out, StringComparison.Ordinal);
        Assert.Contains("Line 7", plcs.Out, StringComparison.Ordinal);
    }

    // An account whose roles do not allow editing is refused by the route
    // and nothing is saved, the file left where it was: the terminal must
    // not open a way past the roles the page keeps.
    [Fact]
    public async Task AnObserver_CannotImport()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        await host.AdminAsync();
        await host.SignedInAsync("Olga", Password, Role.Observer);
        string file = Path.Combine(_incoming, "line1.json");
        await File.WriteAllTextAsync(file, StationFile.Json(), Ct);

        Run imported = await RunAsync(host, ["stations", "import", file, "--account", "Olga"], Password);

        Assert.Equal(ExitCode.Forbidden, imported.Exit);
        Assert.True(File.Exists(file));
        Assert.Empty(Directory.GetFiles(host.Stations));
    }

    // A station's saved file and what runs are compared field by field; a
    // PLC that does not answer a browse, and a procedure's signature the
    // station's database provider cannot read, are refusals with the route's
    // own message and code 7. Taken for faults, a script would retry what
    // only a person can fix.
    [Fact]
    public async Task TheComparison_AndWhatThePlcAndDatabaseRefuse_AreSaid()
    {
        await using StudioHost host = await IntegratorAsync();
        await ImportAndApplyAsync(host);
        host.SealStation("line1", StationFile.Json("Line1 renamed"));

        Run compared = await RunAsync(host, ["stations", "compare", "line1", "--account", Integrator], Password);
        Run browsed = await RunAsync(host, ["plcs", "browse", "line1", "--account", Integrator], Password);
        Run signature = await RunAsync(host, ["stations", "signature", "line1", "dbo.T", "--account", Integrator], Password);

        Assert.Contains("  online: \"Line1\"", compared.Out, StringComparison.Ordinal);
        Assert.Contains("  saved:  \"Line1 renamed\"", compared.Out, StringComparison.Ordinal);
        Assert.Equal(ExitCode.Declined, browsed.Exit);
        Assert.Contains("PLC", browsed.Error, StringComparison.Ordinal);
        Assert.Equal(ExitCode.Declined, signature.Exit);
        Assert.Contains("cannot read a procedure's signature", signature.Error, StringComparison.Ordinal);
    }

    // Imports line1, sets the credential it names and applies it.
    private async Task<Run> ImportAndApplyAsync(StudioHost host)
    {
        await File.WriteAllTextAsync(Path.Combine(_incoming, "line1.json"), StationFile.Json(), Ct);
        await RunAsync(host, ["stations", "import", _incoming, "--account", Integrator], Password);
        await RunAsync(host, ["credentials", "set", "plant", "--account", Integrator], Password, Connection);
        return await RunAsync(host, ["stations", "apply", "line1", "--stamp", await host.StampOfAsync("line1"), "--reason", "commissioning", "--account", Integrator], Password);
    }

    private static async Task<StudioHost> IntegratorAsync()
    {
        StudioHost host = await StudioHost.StartAsync();
        await host.AdminAsync();
        await host.SignedInAsync(Integrator, Password, Role.Integrator);
        return host;
    }
}
