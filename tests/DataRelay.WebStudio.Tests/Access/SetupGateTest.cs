using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Xunit;

namespace DataRelay.WebStudio.Tests.Access;

public sealed class SetupGateTest : IDisposable
{
    private static readonly AuditActor By = new("Admin", AuditActor.Setup, "127.0.0.1");

    private readonly string _directory = Directory.CreateTempSubdirectory("datarelay-gate-").FullName;
    private readonly AuditLog _audit;

    public SetupGateTest() => _audit = new AuditLog(Path.Combine(_directory, "audit"), TestSeal.In(_directory), TimeProvider.System);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // While no account exists, a request from this machine (as ThisComputer
    // tells it: loopback or the local channel) may create the first one with
    // no code, since only someone with access to the machine can make it.
    // Asking for a code here would lock the installer out of a fresh
    // installation.
    [Fact]
    public async Task NoAccounts_ThisMachineNeedsNoCode()
    {
        SetupGate gate = new(await OpenAsync());

        Assert.True(gate.Allows(fromThisComputer: true, code: null));
    }

    // While no account exists, the first one can be created from another
    // computer only with the one-time code from the log, typed in either
    // case; no code or a wrong one is refused.
    [Fact]
    public async Task NoAccounts_AnotherComputerNeedsTheCode()
    {
        SetupGate gate = new(await OpenAsync());

        Assert.False(gate.Allows(fromThisComputer: false, code: null));
        Assert.False(gate.Allows(fromThisComputer: false, "WRONG-CODE0"));
        Assert.True(gate.Allows(fromThisComputer: false, gate.Code!.ToLowerInvariant()));
    }

    // Once the first account exists the setup gate is shut for good: no code
    // is shown any more and none opens it, not even from this machine.
    [Fact]
    public async Task OnceAnAccountExists_TheGateIsShut()
    {
        UserStore users = await OpenAsync();
        SetupGate gate = new(users);
        string code = gate.Code!;
        await users.AddFirstAsync("Admin", "a long enough secret", By, Ct);

        Assert.False(gate.IsOpen);
        Assert.Null(gate.Code);
        Assert.False(gate.Allows(fromThisComputer: true, code));
    }

    // A request that finds the gate taken is told why, by the state the gate
    // is in: busy while the first account or a restore is under way, about to
    // restart once a restore is in place, done once an account exists. A
    // wrong answer sends a person to retry what can no longer happen, or to
    // wait for what is already done.
    [Fact]
    public async Task TheGateTaken_IsRefusedForWhatItIsTakenFor()
    {
        UserStore users = await OpenAsync();
        SetupGate gate = new(users);
        using IDisposable? turn = gate.TryTake();
        Assert.NotNull(turn);
        string busy = RefusalOf(gate.TakenRefusal());

        gate.Restore();
        string restoring = RefusalOf(gate.TakenRefusal());

        SetupGate after = new(users);
        await users.AddFirstAsync("Admin", "a long enough secret", By, Ct);
        string done = RefusalOf(after.TakenRefusal());

        Assert.Equal(["access.setupBusy", "firstStart.restarting", "access.setupAlreadyDone"], [busy, restoring, done]);
    }

    // The roles are a ladder, each step holding every power of the step
    // beneath it and more: the maintainer keeps a line running without
    // changing what it does, the accounts start at the administrator, and
    // the key copy, where the audit log is copied and four eyes are the owner's
    // alone: with any of them an administrator could rise above what they
    // are, or hide it. The auditor stands
    // apart: it reads the log, whether it is being copied, and process logs
    // with their aliases told back, and nothing of the plant. A step that
    // lost a power of the step beneath would leave somebody promoted unable
    // to do what they did.
    [Fact]
    public void Roles_AreALadder_AndTheAuditorStandsApart()
    {
        Role[] ladder = [Role.Observer, Role.Operator, Role.Maintainer, Role.Integrator, Role.Administrator, Role.Owner];
        foreach ((Role lower, Role higher) in ladder.Zip(ladder.Skip(1)))
        {
            Assert.ProperSubset(new HashSet<Capability>(RoleCapabilities.Of(higher, [])), new HashSet<Capability>(RoleCapabilities.Of(lower, [])));
        }

        Assert.DoesNotContain(Capability.EditConfiguration, RoleCapabilities.Of(Role.Maintainer, []));
        Assert.DoesNotContain(Capability.ManageUsers, RoleCapabilities.Of(Role.Integrator, []));
        Assert.DoesNotContain(Capability.ApproveStations, RoleCapabilities.Of(Role.Maintainer, []));
        Assert.DoesNotContain(Capability.ManageKeyCopy, RoleCapabilities.Of(Role.Administrator, []));
        Assert.DoesNotContain(Capability.ManageAuditCopy, RoleCapabilities.Of(Role.Administrator, []));
        Assert.DoesNotContain(Capability.ManageFourEyes, RoleCapabilities.Of(Role.Administrator, []));
        Assert.Equal([Capability.ReadAudit, Capability.ViewAuditCopy, Capability.TranslateLogs], RoleCapabilities.Of(Role.Auditor, []));
    }

    public void Dispose()
    {
        _audit.Dispose();
        Directory.Delete(_directory, recursive: true);
    }

    private static string RefusalOf(IResult result) =>
        Assert.IsType<JsonHttpResult<Refusal>>(result).Value!.Code;

    private Task<UserStore> OpenAsync() => UserStore.OpenAsync(AccessSetup.FolderIn(_directory, TestSeal.In(_directory)), _audit, CheapHashing.Iterations, Ct);
}
