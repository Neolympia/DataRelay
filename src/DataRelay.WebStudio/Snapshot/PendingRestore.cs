using System.Text.Json;
using System.Text.Json.Serialization;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;

namespace DataRelay.WebStudio.Snapshot;

// A snapshot waiting for the next start to take the place of the data folder,
// when nothing is running on it yet: the line does not change under anyone's
// hands, and no part is ever left reading the old files beside the new.
// Sealed with the data key, as the snapshot file was. It keeps the role of
// whoever asked for it, which decides what the start puts back
// (SnapshotFolders.ReplaceWith); one without it will not be read, rather
// than be taken for a restore of everything.
public sealed class PendingRestore(SealedFolder folder)
{
    public const string Name = "pending";

    public bool IsWaiting => folder.Holds(Name);

    public (SealedState State, Waiting? Snapshot) Read()
    {
        (SealedState state, byte[]? value) = folder.Open(Name);
        if (value is null)
        {
            return (state, null);
        }

        try
        {
            return (state, JsonSerializer.Deserialize<Waiting>(value));
        }
        catch (JsonException)
        {
            return (SealedState.Unreadable, null);
        }
    }

    public void Put(SnapshotContent content, string? by, Role restorer, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(content);
        folder.Write(Name, JsonSerializer.SerializeToUtf8Bytes(new Waiting { Content = content, By = by, Restorer = restorer, At = at }));
    }

    public void Cancel() => folder.Delete(Name);

    public sealed class Waiting
    {
        public required SnapshotContent Content { get; init; }

        public string? By { get; init; }

        [JsonConverter(typeof(JsonStringEnumConverter<Role>))]
        public required Role Restorer { get; init; }

        public required DateTimeOffset At { get; init; }
    }
}
