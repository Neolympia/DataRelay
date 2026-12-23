using System.Text.Json;
using DataRelay.Engine.Secrets;

namespace DataRelay.WebStudio.Stations;

// One sealed file for each station's saved file, beside the audit log: who
// saved it and who approved it. A file that will not open is as good as none:
// nobody is known to have saved the text, so nobody can approve it.
public sealed class DraftFolder(string dataDirectory, DataSeal seal)
{
    private static readonly JsonSerializerOptions Format = new()
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };

    private readonly SealedFolder _files = SealedIn(dataDirectory, seal);

    public static string DirectoryIn(string dataDirectory) => Path.Combine(dataDirectory, "drafts");

    public static SealedFolder SealedIn(string dataDirectory, DataSeal seal) => new(DirectoryIn(dataDirectory), "station draft", seal);

    public DraftRecord? Read(string id)
    {
        if (_files.Open(id).Value is not { } value)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<DraftRecord>(value, Format);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public void Write(string id, DraftRecord record) => _files.Write(id, JsonSerializer.SerializeToUtf8Bytes(record, Format));

    // Puts back what was there before a save that failed, or nothing. A disk
    // that refuses that too leaves a record of another text, which counts as
    // none: the failure of the save is the one to report.
    public void PutBack(string id, DraftRecord? record)
    {
        try
        {
            if (record is null)
            {
                _files.Delete(id);
            }
            else
            {
                Write(id, record);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
