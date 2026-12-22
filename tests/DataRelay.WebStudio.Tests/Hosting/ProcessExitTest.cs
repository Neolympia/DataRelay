using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Hosting;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

public sealed class ProcessExitTest
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // A fault nothing foresaw, thrown anywhere in the start, ends the process
    // with exit code 1 and is written to the report as event 6022, the
    // console writer left untouched; tried with an exception thrown after an
    // await. Lost, it would end the process as a crash with no reason, and
    // under the Windows service nothing would say why the plant stopped.
    [Fact]
    public async Task AFaultInTheStart_EndsWithOne_AndIsReported()
    {
        var report = new RecordingLogger();
        using var console = new StringWriter();

        int exitCode = await ProcessExit.RunAsync(report, new ProcessExit.Where.AtConsole(console), async _ =>
        {
            await Task.Yield();
            throw new InvalidOperationException("a fault nothing foresaw");
        }).WaitAsync(Ct);

        Assert.Equal(ExitCode.Fault, exitCode);
        Assert.Equal([6022], report.Events);
        Assert.Empty(console.ToString());
    }

    // A refusal ends with exit code 2 and its reason goes to the console
    // writer at a console, to the report and nowhere else under a service;
    // tried at a console and under systemd (the Windows service cannot run
    // in a test). A reason written where nobody reads it, such as the
    // console of a service, leaves a mistake made while installing for
    // somebody to guess.
    [Fact]
    public async Task ARefusal_EndsWithTwo_AndIsSaidWhereItCanBeRead()
    {
        var atConsole = new RecordingLogger();
        using var console = new StringWriter();
        var asService = new RecordingLogger();

        int fromConsole = await ProcessExit.RunAsync(atConsole, new ProcessExit.Where.AtConsole(console), exit => Task.FromResult(exit.Refuse("the port is wrong"))).WaitAsync(Ct);
        int fromService = await ProcessExit.RunAsync(asService, new ProcessExit.Where.UnderSystemd(), exit => Task.FromResult(exit.Refuse("the port is wrong"))).WaitAsync(Ct);

        Assert.Equal(ExitCode.Refused, fromConsole);
        Assert.Equal("the port is wrong", console.ToString().Trim());
        Assert.Empty(atConsole.Events);
        Assert.Equal(ExitCode.Refused, fromService);
        Assert.Equal([6008], asService.Events);
        Assert.Contains("the port is wrong", Assert.Single(asService.Messages), StringComparison.Ordinal);
    }

    // The exit code a start returns is the process's, unchanged, and outside
    // the Windows service nothing owns the service manager; tried at a
    // console with 0 and with the code of a restore at the first start (the
    // Windows service, where the owner passes the code on, cannot run in a
    // test). A code changed on the way out would keep a service manager from
    // starting DataRelay again, or start it again when it should not.
    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public async Task TheStartsExitCode_IsTheProcesss(int code)
    {
        ServiceOwner? owner = null;

        int exitCode = await ProcessExit.RunAsync(new RecordingLogger(), new ProcessExit.Where.AtConsole(TextWriter.Null), exit =>
        {
            owner = exit.Owner;
            return Task.FromResult(code);
        }).WaitAsync(Ct);

        Assert.Equal(code, exitCode);
        Assert.Null(owner);
    }
}
