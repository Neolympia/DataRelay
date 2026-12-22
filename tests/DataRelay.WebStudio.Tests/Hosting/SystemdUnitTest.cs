using System.Globalization;
using DataRelay.Engine.Hosting;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

public sealed class SystemdUnitTest
{
    private static string[] Unit() =>
        File.ReadAllLines(Path.Combine(Repository.Root(), "scripts", "datarelay.service"));

    // Rule: the unit we ship gives the program more time to stop than the
    // longest the host waits for the engine. Risk: with less, systemd kills the
    // process in the middle of a run, before the engine has logged what it
    // could not wait for.
    [Fact]
    public void TimeoutStopSec_IsAboveTheEnginesCeiling()
    {
        string value = Unit().Single(line => line.StartsWith("TimeoutStopSec=", StringComparison.Ordinal))["TimeoutStopSec=".Length..];

        Assert.True(
            TimeSpan.FromSeconds(int.Parse(value, CultureInfo.InvariantCulture)) > EngineSetup.ShutdownCeiling,
            $"TimeoutStopSec={value} does not exceed the engine's ceiling of {EngineSetup.ShutdownCeiling}.");
    }

    // Rule: the unit we ship sets no limit on how long the start may take.
    // Risk: with the key passwords on, DataRelay tells systemd it is ready
    // only once an administrator has unlocked the data key, so with systemd's
    // default of 90 seconds the service is killed and started again for as
    // long as nobody types a password.
    [Fact]
    public void TimeoutStartSec_IsInfinity()
    {
        Assert.Contains("TimeoutStartSec=infinity", Unit());
    }

    // Rule: the unit we ship restricts nothing in /proc, whatever the value of
    // ProtectProc or ProcSubset. Risk: .NET recognises systemd by reading its
    // parent's entry there; hidden, the program never reports that it is ready,
    // and systemd restarts it for ever with no error in the log.
    [Fact]
    public void Unit_LeavesTheParentProcessVisible()
    {
        Assert.DoesNotContain(Unit(), line =>
            line.StartsWith("ProtectProc=", StringComparison.Ordinal) || line.StartsWith("ProcSubset=", StringComparison.Ordinal));
    }
}
