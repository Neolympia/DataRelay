using DataRelay.Engine.Secrets;

namespace DataRelay.WebStudio.Tests.Stations;

// A resolver that holds no credential.
internal sealed class NoSecrets : ISecretResolver
{
    public Credential? Resolve(string name) => null;

    public SealedState StateOf(string name) => SealedState.Absent;
}
