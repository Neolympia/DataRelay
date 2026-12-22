namespace DataRelay.Engine.Secrets;

public interface ISecretResolver
{
    // Null when nothing is registered under that name; the caller decides
    // whether that is fatal, and whether the credential's provider serves.
    Credential? Resolve(string name);

    // Whether a name Resolve gave nothing for is kept at all: a resolver that
    // keeps credentials in files tells one that will not open from one never
    // set, so whoever reads the reason restores a key instead of setting a
    // credential that is there.
    SealedState StateOf(string name);
}
