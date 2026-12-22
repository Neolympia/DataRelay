using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Tests.Hosting;
using Xunit;
using static DataRelay.WebStudio.Tests.Commands.CommandRun;

namespace DataRelay.WebStudio.Tests.Commands;

// The terminal's commands for the databases' credentials, against the real
// studio over its local channel.
public sealed class CredentialCommandsTest
{
    private const string Integrator = "Ivo";
    private const string Password = "Ivo's long enough secret";
    private const string Connection = "sql01;Plant;dr;UnaPasswordRiconoscibile";

    // A connection string asked without echo is kept under its name, with the
    // only provider offered, and takes effect in the running DataRelay at
    // once, without a restart; the list names it and never shows the value,
    // and it can be removed. A value in the arguments would be readable by
    // every account on the computer, and one shown back by the list would
    // reach every screen and log the terminal writes to.
    [Fact]
    public async Task ACredential_IsSetFromWhatIsAsked_ListedWithoutItsValue_AndRemoved()
    {
        await using StudioHost host = await IntegratorAsync();

        Run set = await RunAsync(host, ["credentials", "set", "PlantDb", "--account", Integrator], Password, Connection);
        Run listed = await RunAsync(host, ["credentials", "list", "--account", Integrator], Password);
        Run json = await RunAsync(host, ["credentials", "list", "--json", "--account", Integrator], Password);
        bool keptAtOnce = host.Service<SealedSecrets>().StateOf("PlantDb") == SealedState.Sealed;
        Run removed = await RunAsync(host, ["credentials", "remove", "PlantDb", "--account", Integrator], Password);

        Assert.Equal((ExitCode.Done, 2), (set.Exit, set.Asked));
        Assert.True(keptAtOnce);
        Assert.Contains("PLANTDB", listed.Out, StringComparison.Ordinal);
        Assert.All(new[] { set.Out, listed.Out, json.Out }, text => Assert.DoesNotContain("UnaPasswordRiconoscibile", text, StringComparison.Ordinal));
        Assert.Equal(ExitCode.Done, removed.Exit);
        Assert.Equal(SealedState.Absent, host.Service<SealedSecrets>().StateOf("PlantDb"));
    }

    // The terminal says whether a credential's database answers, all of them or
    // one asked now, as the page does. Risk: a computer with no browser where
    // a connection kept can be tried only by starting a station on it.
    [Fact]
    public async Task ACredentialsDatabase_IsCheckedFromTheTerminal()
    {
        await using StudioHost host = await IntegratorAsync();
        await RunAsync(host, ["credentials", "set", "PlantDb", "--account", Integrator], Password, Connection);

        Run all = await RunAsync(host, ["credentials", "standings", "--account", Integrator], Password);
        Run one = await RunAsync(host, ["credentials", "check", "PlantDb", "--account", Integrator], Password);
        Run absent = await RunAsync(host, ["credentials", "check", "Nowhere", "--account", Integrator], Password);

        Assert.All(new[] { all, one }, run => Assert.Equal(ExitCode.Done, run.Exit));
        Assert.All(new[] { all.Out, one.Out }, text => Assert.Contains("Online", text, StringComparison.Ordinal));
        Assert.Equal(ExitCode.Declined, absent.Exit);
    }

    // A name or value the route refuses keeps nothing, with the route's own
    // message: the command leaves to the route what a credential needs, so the
    // terminal and the page cannot differ.
    [Fact]
    public async Task WhatTheRouteRefuses_KeepsNothing()
    {
        await using StudioHost host = await IntegratorAsync();

        Run badName = await RunAsync(host, ["credentials", "set", "bad-name", "--account", Integrator], Password, Connection);
        Run badValue = await RunAsync(host, ["credentials", "set", "PlantDb", "--account", Integrator], Password, "not a connection");
        Run badProvider = await RunAsync(host, ["credentials", "set", "PlantDb", "--provider", "nope", "--account", Integrator], Password, Connection);

        Assert.All(new[] { badName, badValue, badProvider }, run => Assert.Equal(ExitCode.Declined, run.Exit));
        Assert.Contains("not a connection string", badValue.Error, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(host.Secrets, "credential-*"));
    }

    // With more than one provider offered, a credential set without
    // --provider is refused naming them all, before its value is asked; with
    // --provider it is kept for the one named. A credential kept for a
    // provider guessed would send its stations' procedures to a kind of
    // database they were not written for, and a value asked for nothing is
    // typed for nothing.
    [Fact]
    public async Task WithSeveralProviders_TheOneNamedIsKept()
    {
        PieceCatalog test = TestCatalog.Instance;
        var catalog = new PieceCatalog(test.Controllers, test.Protocols, test.Bridges, [.. test.Providers, new TestDatabaseProvider("other", new NoDatabase(), new TestConnectionFormat())]);
        await using StudioHost host = await IntegratorAsync(catalog);

        Run unnamed = await RunAsync(host, ["credentials", "set", "PlantDb", "--account", Integrator], Password, Connection);
        Run named = await RunAsync(host, ["credentials", "set", "PlantDb", "--provider", "other", "--account", Integrator], Password, Connection);
        Run listed = await RunAsync(host, ["credentials", "list", "--account", Integrator], Password);

        Assert.Equal((ExitCode.Refused, 1), (unnamed.Exit, unnamed.Asked));
        Assert.Contains("test, other", unnamed.Error, StringComparison.Ordinal);
        Assert.Equal(ExitCode.Done, named.Exit);
        Assert.Contains("PLANTDB  other  Sealed", listed.Out, StringComparison.Ordinal);
    }

    private static async Task<StudioHost> IntegratorAsync(PieceCatalog? catalog = null)
    {
        StudioHost host = await StudioHost.StartAsync(catalog: catalog);
        await host.AdminAsync();
        await host.SignedInAsync(Integrator, Password, Role.Integrator);
        return host;
    }
}
