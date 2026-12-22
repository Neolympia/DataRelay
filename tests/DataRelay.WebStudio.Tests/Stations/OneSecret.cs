using DataRelay.Engine.Secrets;

namespace DataRelay.WebStudio.Tests.Stations;

// Holds a single credential, set for the test provider unless another
// provider is given.
internal sealed class OneSecret(string name, string provider = TestDatabaseProvider.TestName) : ISecretResolver
{
    public Credential? Resolve(string requested) =>
        requested == name ? new Credential(provider, new Secret(TestStation.Connection)) : null;

    public SealedState StateOf(string requested) => requested == name ? SealedState.Sealed : SealedState.Absent;
}
