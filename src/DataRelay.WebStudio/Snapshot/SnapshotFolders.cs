using System.Security.Cryptography;
using System.Text;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.AuditCopy;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Snapshot;

// The folders a snapshot is taken from and put back into. Files are taken
// as their bytes, so what was sealed stays sealed under the same key.
public sealed class SnapshotFolders(IReadOnlyList<SnapshotPart> parts, SealedFolder accounts)
{
    private static readonly char[] ReadOtherwise = ['\\', ':'];

    // A file gone between the listing and the reading, as one replaced or
    // rejected meanwhile by a protocol's library, was not there to be taken. One
    // that is there and will not be read stops the snapshot: without it, a
    // restore would remove that file. They are all held in memory, that of the
    // process the stations run in: the reading stops at the first past most
    // bytes, before that file is read.
    public SnapshotContent Collect(string computer, DateTimeOffset at, long most = InstallationSnapshot.MaxFileBytes)
    {
        long taken = 0;
        List<SnapshotEntry> files = [];
        foreach (SnapshotPart part in parts)
        {
            foreach (string path in Held(part))
            {
                string file = OnDisk(part, path);
                try
                {
                    taken += new FileInfo(file).Length;
                    if (taken > most)
                    {
                        throw new SnapshotTooLargeException();
                    }

                    files.Add(new SnapshotEntry { Part = part.Name, Path = path, Content = File.ReadAllBytes(file) });
                }
                catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
                {
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    throw new SnapshotUnreadableException(file, e);
                }
            }
        }

        return new SnapshotContent { MadeAt = at, Computer = computer, Files = files };
    }

    // A snapshot is sealed with the data key, so only its holder made it; the
    // rules still hold, since one wrong path would write outside the data
    // folder. Every file belongs to a part that takes it, once, in a subfolder
    // only where the part reaches into them, since a file there would never
    // be taken or removed again; and the accounts open and have an owner,
    // the one role that can manage every other, since anything else would
    // lock everybody out at the next start.
    public bool CanBeRestored(SnapshotContent content, byte[]? key = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        // The format's rule against nulls does not reach a list's elements.
        if (content.Files.Any(file => file is null
            || file.Path is null
            || file.Content is null
            || PartOf(file) is not { } part
            || !IsPlain(file.Path)
            || (!part.WholeTree && file.Path.Contains('/', StringComparison.Ordinal))
            || !part.Holds(file.Path)))
        {
            return false;
        }

        if (content.Files.Select(file => (file.Part, file.Path.ToUpperInvariant())).Distinct().Count() != content.Files.Count)
        {
            return false;
        }

        SnapshotEntry? users = content.Files.SingleOrDefault(file => file.Part == SnapshotPart.Accounts);
        return users is not null
            && (key is null ? accounts.Unseal(UserStore.FileName, users.Content) : accounts.UnsealUnder(key, UserStore.FileName, users.Content)) is { } text
            && UserStore.AccountsIn(Encoding.UTF8.GetString(text))?.Any(account => account.Role == Role.Owner) == true;
    }

    // Whether this computer can hold every file of a snapshot that
    // CanBeRestored, by writing each under its name, empty, in a folder made
    // for it and removed: only the system knows which names it takes, their
    // length, and that one file cannot be another's folder. One it refuses, or
    // keeps under another name, would stop the restore half way, and every
    // start after it. A folder of the installation's own standing where a file
    // goes would stop it too.
    public bool CanBeWritten(SnapshotContent content, string trial)
    {
        ArgumentNullException.ThrowIfNull(content);
        try
        {
            // One left there by a check cut short would count among the files.
            Clear();
            foreach (SnapshotEntry file in content.Files)
            {
                if (Directory.Exists(OnDisk(PartOf(file)!, file.Path)))
                {
                    return false;
                }

                PrivateFile.Replace(InTrial(file), _ => { });
            }

            return Directory.EnumerateFiles(trial, "*", SearchOption.AllDirectories).ToHashSet(StringComparer.OrdinalIgnoreCase)
                .SetEquals(content.Files.Select(InTrial));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
        finally
        {
            Clear();
        }

        void Clear()
        {
            if (Directory.Exists(trial))
            {
                Directory.Delete(trial, recursive: true);
            }
        }

        string InTrial(SnapshotEntry file) => Path.Combine(trial, file.Part, file.Path.Replace('/', Path.DirectorySeparatorChar));
    }

    // Every part the restorer reaches ends as the snapshot holds it: what it
    // does not hold goes, by the exact name, since on a file system that tells
    // case apart a Line1 of before would otherwise run beside the snapshot's
    // line1. A restorer who may not give every role gets the accounts
    // RoleHierarchy.Restores allows and keeps the others as they are now, and
    // one who may not choose where the audit log is copied, or whether a
    // station's change takes two people, leaves that as it is: a restore is no
    // way around the rules of who manages whom. Each step can be done again, so
    // a start cut short does the whole of it over: the accounts kept are read
    // from the file the step before wrote, which holds them unchanged. The
    // rules are held here too, before anything is touched, so no caller can
    // write outside a part by skipping them.
    public void ReplaceWith(SnapshotContent content, Role restorer)
    {
        if (!CanBeRestored(content))
        {
            throw new InvalidDataException("The snapshot holds what cannot be put in place, or no owner's account.");
        }

        byte[]? accountsAfter = RoleHierarchy.RestoresEveryone(restorer) ? null : UserStore.FileOf(AccountsAfter(content, restorer));
        foreach (SnapshotPart part in Reached(restorer))
        {
            SnapshotEntry[] kept = [.. content.Files.Where(file => file.Part == part.Name)];
            foreach (string path in Held(part).Except(kept.Select(file => file.Path), StringComparer.Ordinal))
            {
                File.Delete(OnDisk(part, path));
            }

            foreach (SnapshotEntry file in kept)
            {
                PrivateFile.Replace(OnDisk(part, file.Path), stream => stream.Write(file.Content));
            }
        }

        if (accountsAfter is not null)
        {
            accounts.Write(UserStore.FileName, accountsAfter);
        }
    }

    // The parts whose files a restorer replaces; the accounts, without the
    // power over all of them, are changed one by one instead.
    private IEnumerable<SnapshotPart> Reached(Role restorer)
    {
        IReadOnlySet<Capability> may = RoleCapabilities.Of(restorer, []);
        return parts.Where(part => part.Name switch
        {
            SnapshotPart.Accounts => RoleHierarchy.RestoresEveryone(restorer),
            SnapshotPart.AuditCopy => may.Contains(Capability.ManageAuditCopy),
            SnapshotPart.FourEyes => may.Contains(Capability.ManageFourEyes),
            _ => true
        });
    }

    // What ReplaceWith is about to add, change and remove, by name and never
    // by value, for the audit log: counts alone would read the same for a
    // snapshot of today and for one with a station, a credential or a password
    // changed inside it. Asked before ReplaceWith.
    public string Differences(SnapshotContent content, Role restorer)
    {
        ArgumentNullException.ThrowIfNull(content);
        SnapshotContent now;
        try
        {
            now = Collect(string.Empty, default);
        }
        catch (SnapshotUnreadableException e)
        {
            return $"what it changes is not known, since {e.File} would not be read";
        }
        catch (SnapshotTooLargeException)
        {
            return "what it changes is not known, since the data folder of now is too large to be compared";
        }

        List<string> told = [];
        foreach (SnapshotPart part in Reached(restorer).Where(part => part.Name != SnapshotPart.Accounts))
        {
            Dictionary<string, byte[]> before = SaidIn(part, now);
            Dictionary<string, byte[]> after = SaidIn(part, content);
            Tell(part.Word, before, after);
            if (part.Name == SnapshotPart.AuditCopy)
            {
                TellDestination(DestinationIn(before), DestinationIn(after));
            }
        }

        if (Current() is { } current)
        {
            Tell("account", ByName(current), ByName(After(content, restorer)));
        }
        else
        {
            told.Add("the accounts of before would not open");
        }

        return told.Count == 0 ? "nothing differs from what was there" : string.Join("; ", told);

        // Where the log goes from now on is what whoever reads it has to know.
        void TellDestination(string? before, string? after)
        {
            if (before != after)
            {
                told.Add($"the audit log is copied to {(after is null ? "no server" : GivenName.Quoted(after))}, before to {(before is null ? "no server" : GivenName.Quoted(before))}");
            }
        }

        void Tell(string word, Dictionary<string, byte[]> before, Dictionary<string, byte[]> after)
        {
            Name("added", after.Keys.Except(before.Keys, StringComparer.Ordinal));
            Name("changed", after.Keys.Where(name => before.TryGetValue(name, out byte[]? was) && !was.AsSpan().SequenceEqual(after[name])));
            Name("removed", before.Keys.Except(after.Keys, StringComparer.Ordinal));

            void Name(string how, IEnumerable<string> names)
            {
                string all = string.Join(", ", names.Order(StringComparer.Ordinal).Select(GivenName.Quoted));
                if (all.Length > 0)
                {
                    told.Add($"{how} {word} {all}");
                }
            }
        }
    }

    private static string? DestinationIn(Dictionary<string, byte[]> said) =>
        said.TryGetValue(AuditCopySettings.FileName, out byte[]? target) ? AuditCopySettings.TargetIn(target)?.Destination : null;

    private static Dictionary<string, byte[]> SaidIn(SnapshotPart part, SnapshotContent content) =>
        content.Files.Where(file => file.Part == part.Name).Select(part.Told).ToDictionary(file => file.Name, file => file.Said, StringComparer.Ordinal);

    // Each account as its file writes it, without what decides nothing about
    // access.
    private static Dictionary<string, byte[]> ByName(IReadOnlyList<UserAccount> accounts) =>
        accounts.ToDictionary(account => account.Name, account => UserStore.FileOf([account with { Language = null, Still = false }]), StringComparer.Ordinal);

    private IReadOnlyList<UserAccount> After(SnapshotContent content, Role restorer) =>
        RoleHierarchy.RestoresEveryone(restorer) ? AccountsIn(content) : AccountsAfter(content, restorer);

    // The accounts whose slot of the data key still holds after ReplaceWith:
    // there now and after it, with the same password, and still of a role
    // that holds one. Asked before ReplaceWith, which replaces the accounts
    // of now; none when those will not open.
    public IReadOnlyList<string> KeepingTheirSlot(SnapshotContent content, Role restorer)
    {
        ArgumentNullException.ThrowIfNull(content);
        Dictionary<string, string?> now = (Current() ?? []).ToDictionary(account => account.Name, account => account.PasswordHash, StringComparer.OrdinalIgnoreCase);
        return [.. After(content, restorer).Where(account => account.HoldsKeySlot && now.TryGetValue(account.Name, out string? hash) && hash == account.PasswordHash).Select(account => account.Name)];
    }

    // The accounts of now the restorer may not give, then those of the
    // snapshot they may, but for a name already kept. Read before anything
    // is touched: accounts of now that will not open stop the restore whole.
    private IReadOnlyList<UserAccount> AccountsAfter(SnapshotContent content, Role restorer)
    {
        IReadOnlyList<UserAccount> current = Current()
            ?? throw new InvalidDataException("The accounts of now will not open, so a restore that keeps some of them cannot be done.");

        UserAccount[] kept = [.. current.Where(account => !RoleHierarchy.Restores(restorer, account.Role))];
        return
        [
            .. kept,
            .. AccountsIn(content).Where(account => RoleHierarchy.Restores(restorer, account.Role)
                && !kept.Any(other => other.Name.Equals(account.Name, StringComparison.OrdinalIgnoreCase)))
        ];
    }

    // The accounts of now, none without a file; null when it will not open.
    private IReadOnlyList<UserAccount>? Current()
    {
        (SealedState state, byte[]? now) = accounts.Open(UserStore.FileName);
        return state == SealedState.Absent ? []
            : now is null ? null
            : UserStore.AccountsIn(Encoding.UTF8.GetString(now));
    }

    // Those of a snapshot that CanBeRestored.
    private IReadOnlyList<UserAccount> AccountsIn(SnapshotContent content) =>
        UserStore.AccountsIn(Encoding.UTF8.GetString(accounts.Unseal(UserStore.FileName, content.Files.Single(file => file.Part == SnapshotPart.Accounts).Content)!))!;

    // What tells whether the files a snapshot takes changed: their names,
    // sizes and times of writing, read without opening any of them, so the
    // page asking often never holds a file a save is about to replace. A
    // file sealed again with the same content counts as changed, which only
    // asks for one snapshot more.
    public string Stamp()
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (SnapshotPart part in parts)
        {
            foreach (string path in Held(part))
            {
                var file = new FileInfo(OnDisk(part, path));
                if (file.Exists)
                {
                    hash.AppendData(Encoding.UTF8.GetBytes(FormattableString.Invariant($"{part.Name}\n{path}\n{file.Length}\n{file.LastWriteTimeUtc.Ticks}\n")));
                }
            }
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    // Names and counts, never a value, for whoever is about to restore it and
    // for the audit log. A station's or a credential's name is its file's.
    public SnapshotSummary Summarize(SnapshotContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        SnapshotEntry? users = content.Files.SingleOrDefault(file => file.Part == SnapshotPart.Accounts);
        string? text = users is null || accounts.Unseal(UserStore.FileName, users.Content) is not { } bytes ? null : Encoding.UTF8.GetString(bytes);
        return new SnapshotSummary(
            content.MadeAt,
            content.Computer,
            NamesIn(content, SnapshotPart.Stations, name => name),
            NamesIn(content, SnapshotPart.Credentials, SealedSecrets.NameIn),
            text is null ? 0 : UserStore.AccountsIn(text)?.Count ?? 0,
            content.Files.Any(file => file.Part == SnapshotPart.AuditCopy),
            content.Files.Any(file => file.Part == SnapshotPart.FourEyes),
            content.Files.Any(file => file.Part == SnapshotPart.Https),
            content.Files.Count(file => file.Part == SnapshotPart.Protocols));
    }

    private static string[] NamesIn(SnapshotContent content, string part, Func<string, string?> nameIn) =>
        [.. content.Files.Where(file => file.Part == part).Select(file => nameIn(file.Path[..^DataSeal.Extension.Length])).OfType<string>().Order(StringComparer.Ordinal)];

    private SnapshotPart? PartOf(SnapshotEntry file) => parts.FirstOrDefault(part => part.Name == file.Part);

    // A folder gone while it is listed, as one a protocol's library removes,
    // holds nothing; one that will not be listed stops the snapshot like a
    // file that will not be read.
    private static List<string> Held(SnapshotPart part)
    {
        try
        {
            return Directory.EnumerateFiles(part.Folder, "*", part.WholeTree ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)
                .Select(file => Path.GetRelativePath(part.Folder, file).Replace(Path.DirectorySeparatorChar, '/'))
                .Where(part.Holds)
                .Order(StringComparer.Ordinal)
                .ToList();
        }
        catch (DirectoryNotFoundException)
        {
            return [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new SnapshotUnreadableException(part.Folder, e);
        }
    }

    private static string OnDisk(SnapshotPart part, string path) =>
        Path.Combine(part.Folder, path.Replace('/', Path.DirectorySeparatorChar));

    // Relative, without a step out or a name a system would read otherwise.
    private static bool IsPlain(string path) =>
        path.Length > 0
        && path.Split('/').All(step => step.Length > 0 && step != "." && step != ".." && step.IndexOfAny(ReadOtherwise) < 0)
        && !Path.IsPathRooted(path);
}
