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

    public (SealedState State, Waiting? Snapshot) Read() => Parsed(folder.Open(Name));

    // For the start: a file held for a moment, by an antivirus or a backup
    // agent, is tried again, and one that stays out of reach throws IOException
    // or UnauthorizedAccessException. Taken for one that does not open, it would
    // leave a restore cut short as it is, and the plant running on the mix.
    public async Task<(SealedState State, Waiting? Snapshot)> ReadAtStartAsync(TimeProvider clock, CancellationToken ct)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return Parsed(folder.OpenInReach(Name));
            }
            catch (Exception e) when (attempt < InstallationSnapshot.ReadAttempts && (e is IOException or UnauthorizedAccessException))
            {
                await Task.Delay(InstallationSnapshot.BetweenAttempts, clock, ct);
            }
        }
    }

    private static (SealedState State, Waiting? Snapshot) Parsed((SealedState State, byte[]? Value) opened)
    {
        (SealedState state, byte[]? value) = opened;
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
