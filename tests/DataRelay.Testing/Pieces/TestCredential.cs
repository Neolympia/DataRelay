using DataRelay.Engine.Secrets;

namespace DataRelay.Testing;

// A credential set for the test provider.
public static class TestCredential
{
    public static Credential Of(string connection) => new(TestDatabaseProvider.TestName, new Secret(connection));
}
