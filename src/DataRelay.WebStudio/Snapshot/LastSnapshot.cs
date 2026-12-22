using System.Text.Json;
using DataRelay.Engine.Secrets;

namespace DataRelay.WebStudio.Snapshot;

// When the last snapshot was made and the stamp of the files it held, so the
// page can say when one no longer matches the data folder. A snapshot
// restored here counts as made here, since whoever restored it holds that
// very file.
public sealed class LastSnapshot(SealedFolder folder)
{
    private const string Name = "last";

    // A file that will not open is taken as no snapshot: the page then asks
    // for one, which is the safe mistake.
    public Made? Read()
    {
        if (folder.Open(Name).Value is not { } value)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<Made>(value);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public void Save(string stamp, DateTimeOffset at) =>
        folder.Write(Name, JsonSerializer.SerializeToUtf8Bytes(new Made(at, stamp)));

    public sealed record Made(DateTimeOffset At, string Stamp);
}
