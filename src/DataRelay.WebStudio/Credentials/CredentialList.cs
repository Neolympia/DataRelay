using DataRelay.Engine.Secrets;

namespace DataRelay.WebStudio.Credentials;

// KeyState tells whoever sets a credential that nothing can be saved while the
// key will not open; Providers, which database providers one can be set for.
public sealed record CredentialList(DataKeyState KeyState, IReadOnlyList<ProviderView> Providers, IReadOnlyList<CredentialView> Credentials);
