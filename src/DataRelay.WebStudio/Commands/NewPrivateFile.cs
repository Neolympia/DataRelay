using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Commands;

// A file a command writes out, an API key or a copy of the installation,
// private from its first byte: on Windows with its own access list, this
// account, the administrators and the system alone, nothing inherited from a
// folder that may be shared; on Unix for its owner alone. A file already
// there is refused, never replaced: it may be a key in use or the only copy
// of something.
public static class NewPrivateFile
{
    // What names the file in a refusal ("The key file").
    public static FileStream Create(string path, string what)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string full = Path.GetFullPath(path);
        try
        {
            return OperatingSystem.IsWindows()
                ? CreateOnWindows(full)
                : new FileStream(full, PrivateFile.Options(FileMode.CreateNew, FileAccess.Write));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new CommandException(ExitCode.Refused, $"{what} {full} could not be made: {exception.Message}");
        }
    }

    // A file DataRelay makes for the command, as a copy of the installation:
    // the file is made first, so DataRelay is asked for nothing that could
    // not be kept, then written whole and flushed to the disk; on any failure
    // it goes again, so no half file is taken for a copy, and one that
    // cannot be removed is named.
    public static async Task FillAsync(string path, string what, Func<Task<byte[]>> make, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(make);
        string full = Path.GetFullPath(path);
        FileStream stream = Create(full, what);
        bool made = false;
        try
        {
            byte[] content = await make();
            made = true;
            await using (stream)
            {
                await stream.WriteAsync(content, cancel);
                stream.Flush(flushToDisk: true);
            }
        }
        catch (Exception exception)
        {
            // A stream that failed to write may fail again here; the file
            // goes all the same.
            try
            {
                await stream.DisposeAsync();
            }
            catch (Exception closing) when (closing is IOException or UnauthorizedAccessException)
            {
            }

            string left = Removed(full) ? "" : $" Delete {full}, which {(made ? "holds part of it" : "is empty")}.";
            if (!made)
            {
                if (Naming(exception, left) is { } named)
                {
                    throw named;
                }

                throw;
            }

            throw new CommandException(
                exception is OperationCanceledException ? ExitCode.Interrupted : ExitCode.Fault,
                $"DataRelay made it, but {what.ToLowerInvariant()} {full} could not be written ({exception.Message}): make it again.{left}");
        }
    }

    // A refusal that came before DataRelay made anything, with the file it
    // leaves named when that file would not go; null when there is nothing to
    // add, and the failure goes on as it was.
    public static CommandException? Naming(Exception exception, string left) =>
        left.Length > 0 && exception is CommandException refused
            ? new CommandException(refused.ExitCode, refused.Message + left, refused.Code)
            : null;

    // A file a failed write leaves, removed; false when it stays.
    public static bool Removed(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    [SupportedOSPlatform("windows")]
    private static FileStream CreateOnWindows(string path)
    {
        using WindowsIdentity self = WindowsIdentity.GetCurrent();
        var security = new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.SetOwner(self.User!);
        foreach (SecurityIdentifier sid in new[]
        {
            self.User!,
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null)
        })
        {
            security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl, AccessControlType.Allow));
        }

        return new FileInfo(path).Create(FileMode.CreateNew, FileSystemRights.Write | FileSystemRights.Delete, FileShare.None, 4096, FileOptions.None, security);
    }
}
