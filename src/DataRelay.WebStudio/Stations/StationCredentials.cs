using DataRelay.WebStudio.Credentials;

namespace DataRelay.WebStudio.Stations;

// The credential each station file names, read as written.
public sealed class StationCredentials(StationFolder folder) : INamedCredentials
{
    public async Task<IReadOnlyList<(string Station, string Credential)>> NamedAsync(CancellationToken ct)
    {
        List<(string, string)> found = [];
        foreach (string id in folder.Ids())
        {
            if (StationReader.Read(await folder.ReadAsync(id, ct))?.Database?.Credential is { } credential)
            {
                found.Add((id, credential));
            }
        }

        return found;
    }
}
