using DataRelay.Engine.Configuration;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using DataRelay.Engine.Tests.Runtime;
using Xunit;

namespace DataRelay.Engine.Tests.Configuration;

public sealed class PlantNamesTests
{
    // A station's names are its name, every name its PLC's connection gives
    // (here its address and its machine), its transactions, and its
    // procedures both as written and by their bare name, as a database's
    // messages may quote either. A name left out would be hidden only once
    // some log had carried it in a field of its own.
    [Fact]
    public void AStationsNames_AreAllKnown()
    {
        Station station = TestTransaction.CreateStation("Press4", TestTransaction.Create("FillLine"));
        station = station with { Plc = station.Plc with { Connection = new TestConnection(Machine: "plc-press4.plant") } };

        Assert.Equal(
            ["Press4", "test://plc-press4.plant", "plc-press4.plant", "FillLine", "dbo.Test", "Test"],
            PlantNames.In(station));
    }

    // A station's names with its connection come from the credential it
    // names, resolved as it runs; tried with a station whose credential names
    // a server, a database and a login, read by the format of the provider
    // the credential was set for. A connection the station runs with but
    // nobody made known would leave the driver's errors in the clear.
    [Fact]
    public void AStationsNamesWithItsConnection_TakeTheCredentialItNames()
    {
        Station station = TestTransaction.CreateStation("Press4", TestTransaction.Create("FillLine"));
        var secrets = new OneCredential(station.Database.Credential, new Secret("sql01;Plant;dr_writer;s3cret"));

        IEnumerable<string> names = PlantNames.In(station, secrets, new PieceCatalog([], [], [], [new TestDatabaseProvider(TestDatabaseProvider.TestName, format: new TestConnectionFormat())]));

        Assert.Equal([.. PlantNames.In(station), "sql01", "Plant", "dr_writer"], names);
    }

    private sealed class OneCredential(string name, Secret value) : ISecretResolver
    {
        public Credential? Resolve(string requested) => requested == name ? new Credential(TestDatabaseProvider.TestName, value) : null;

        public SealedState StateOf(string requested) => requested == name ? SealedState.Sealed : SealedState.Absent;
    }
}
