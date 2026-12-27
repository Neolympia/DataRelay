using System.Text.Json;
using DataRelay.Engine.Secrets;

namespace DataRelay.WebStudio.AuditCopy;

// Where the log is copied to, kept in its own file and read once at the start.
// A file that cannot be read leaves no target and sets Unreadable: the copy
// stops, the page says so, and the studio and the engine carry on, since a
// damaged setting of a copy is no reason to stop a plant.
public sealed class AuditCopySettings
{
    // The file's name in the folder AuditCopySetup.FolderIn gives.
    public const string FileName = "target";

    private static readonly JsonSerializerOptions Format = new() { WriteIndented = true };

    private readonly SealedFolder _folder;
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public AuditCopySettings(SealedFolder folder)
    {
        ArgumentNullException.ThrowIfNull(folder);

        _folder = folder;
        (SealedState state, byte[]? content) = folder.Open(FileName);
        Current = content is null ? null : TargetIn(content);
        Unreadable = state == SealedState.Unreadable || (content is not null && Current is null);
    }

    // The target the file's text names; null for one that names none that
    // could be used.
    public static AuditCopyTarget? TargetIn(byte[] content)
    {
        try
        {
            return JsonSerializer.Deserialize<AuditCopyTarget>(content, Format) is { } read && read.Problem() is null ? read : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public AuditCopyTarget? Current { get; private set; }

    public bool Unreadable { get; private set; }

    // Completes at the next change. Ask for it before reading Current, so a
    // change in between is never missed.
    public Task NextChange => Volatile.Read(ref _changed).Task;

    // Null stops the copy.
    public void Save(AuditCopyTarget? target)
    {
        if (target is null)
        {
            _folder.Delete(FileName);
        }
        else
        {
            _folder.Write(FileName, JsonSerializer.SerializeToUtf8Bytes(target, Format));
        }

        Current = target;
        Unreadable = false;
        Interlocked.Exchange(ref _changed, new(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
    }
}
