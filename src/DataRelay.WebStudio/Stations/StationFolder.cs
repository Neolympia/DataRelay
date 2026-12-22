using System.Text;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Secrets;

namespace DataRelay.WebStudio.Stations;

// The offline side: station files in the configuration directory, one per
// station, encrypted with the data key. The reads and the writes are as short
// as a credential's and finish before their task is returned.
public sealed class StationFolder(string directory, DataSeal seal)
{
    private readonly SealedFolder _files = StationFile.SealedIn(directory, seal);

    // False while the key will not open or nothing here can keep one: a save
    // has to be refused before anything is recorded as having been made.
    public bool CanSave => seal.CanSeal;

    public IReadOnlyList<string> Ids() => [.. _files.Names().Where(StationId.IsValid)];

    public bool Holds(string id) => _files.Holds(id);

    // Null when there is no text to give: the file is not there, or will not
    // open. Holds tells the two apart.
    public Task<string?> ReadAsync(string id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(_files.Open(id).Value is { } value ? Encoding.UTF8.GetString(value) : null);
    }

    public Task WriteAsync(string id, string json, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        _files.Write(id, Encoding.UTF8.GetBytes(json));
        return Task.CompletedTask;
    }

    public bool Delete(string id) => _files.Delete(id);
}
