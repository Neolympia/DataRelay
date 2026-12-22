using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;

namespace DataRelay.WebStudio.Credentials;

// Every credential somebody may want to set: those the stations name and those
// already kept, which a station may no longer name. Names differing only in
// case are one credential, shown as a station spells it.
public sealed class CredentialRegister(INamedCredentials stations, SealedSecrets sealedSecrets, PieceCatalog catalog)
{
    public async Task<CredentialList> ListAsync(CancellationToken ct)
    {
        var named = new Dictionary<string, (string Name, SortedSet<string> Stations)>(StringComparer.OrdinalIgnoreCase);
        foreach ((string station, string credential) in await NamedByStationsAsync(ct))
        {
            if (!named.TryGetValue(credential, out var entry))
            {
                entry = (credential, new SortedSet<string>(StringComparer.OrdinalIgnoreCase));
                named[credential] = entry;
            }

            entry.Stations.Add(station);
        }

        foreach (string kept in sealedSecrets.Names().Where(kept => !named.ContainsKey(kept)))
        {
            named[kept] = (kept, new SortedSet<string>(StringComparer.OrdinalIgnoreCase));
        }

        return new CredentialList(
            sealedSecrets.KeyState,
            [.. catalog.Providers.Select(provider => new ProviderView(provider.Name, provider.Label))],
            [
                .. named.Values
                    .OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(entry => ViewOf(entry.Name, entry.Stations))
            ]);
    }

    private CredentialView ViewOf(string name, IEnumerable<string> stations)
    {
        (SealedState state, Credential? kept) = sealedSecrets.Open(name);
        ConnectionReading? connection = kept is null ? null : catalog.Provider(kept.Provider)?.Format.Read(kept.Connection);
        return new CredentialView(name, state, kept?.Provider, connection, [.. stations]);
    }

    // A draft whose name breaks the rules names nothing that could be set: the
    // station's own page reports it.
    private async Task<IEnumerable<(string Station, string Credential)>> NamedByStationsAsync(CancellationToken ct) =>
        (await stations.NamedAsync(ct)).Where(named => SealedSecrets.IsValidName(named.Credential));
}
