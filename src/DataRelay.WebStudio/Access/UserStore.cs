using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Audit;

namespace DataRelay.WebStudio.Access;

// The accounts of this installation, in a file of their own beside the
// engine's data, sealed with the data key like the stations. They are kept
// apart from the station files on purpose: those can sit in a folder chosen
// for the plant, and the people allowed to change them must not follow them
// there.
//
// Every change goes through one place, which writes the whole file anew and
// holds the rules no change may break: names are unique, and whoever makes
// a change may make it (RoleHierarchy), checked against the accounts as they
// are in the same turn as the change. The first account is an owner, and
// since only an owner manages another, never themselves, an owner is always
// left to fix the accounts. The same place records each change in the audit
// log once the rules have let it through, and before it is saved.
public sealed class UserStore : IDisposable
{
    private const int SchemaVersion = 1;
    private const int MinPasswordLength = 12;
    public const int MaxNameLength = 64;

    // Written plainly: the escaping that protects JSON inside a web page is
    // not needed in a file and only makes the hashes harder to read.
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // Roles and grants by name only, as in the station file: a number
        // means nothing to whoever opens the file, and one that is not a role
        // would break every check of what its holder may do.
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) }
    };

    private readonly SealedFolder _folder;
    private readonly AuditLog _audit;
    private readonly int _hashIterations;

    // Checked against when a name does not exist, so that case takes as long
    // as a wrong password for a real user: it costs what their hashes cost.
    private readonly string _decoyHash;
    private readonly SemaphoreSlim _changes = new(1, 1);
    private IReadOnlyList<UserAccount> _users;

    private UserStore(SealedFolder folder, AuditLog audit, int hashIterations, IReadOnlyList<UserAccount> users)
    {
        _folder = folder;
        _audit = audit;
        _hashIterations = hashIterations;
        _decoyHash = PasswordHasher.Decoy(hashIterations);
        _users = users;
    }

    public bool IsEmpty => All.Count == 0;

    public IReadOnlyList<UserAccount> All => Volatile.Read(ref _users);

    // The file's name in the folder AccessSetup.FolderIn gives.
    public const string FileName = "users";

    // The accounts in a users file's text, held to what opening that file asks
    // and to what every later check of an account takes for granted; null for
    // text that falls short.
    public static IReadOnlyList<UserAccount>? AccountsIn(string text)
    {
        try
        {
            return JsonSerializer.Deserialize<UsersFile>(text, Json) is { SchemaVersion: SchemaVersion, Users: { } users } && AllWhole(users)
                ? users
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // A users file's content holding these accounts, as a save writes it.
    public static byte[] FileOf(IReadOnlyList<UserAccount> users) => JsonSerializer.SerializeToUtf8Bytes(new UsersFile(SchemaVersion, users), Json);

    public static Task<UserStore> OpenAsync(SealedFolder folder, AuditLog audit, CancellationToken ct) =>
        OpenCoreAsync(folder, audit, PasswordHasher.Iterations, ct);

    // New passwords hashed at a lower cost, for the tests: every account they
    // create and every sign-in would otherwise pay the full cost, which adds
    // up to a large share of their time. The shipped code may not call it
    // (src/BannedSymbols.txt); hashes already stored verify at the cost they
    // name, whatever this one is.
    public static Task<UserStore> OpenAsync(SealedFolder folder, AuditLog audit, int hashIterations, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(hashIterations);
        return OpenCoreAsync(folder, audit, hashIterations, ct);
    }

    private static Task<UserStore> OpenCoreAsync(SealedFolder folder, AuditLog audit, int hashIterations, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(audit);
        ct.ThrowIfCancellationRequested();

        // Nobody may sign in on a file the service cannot fully read, and
        // whoever has to repair it needs to know which file and where. One
        // that will not open is never taken for no file: that would offer the
        // first account to whoever came first.
        (SealedState state, byte[]? content) = folder.Open(FileName);
        if (state == SealedState.Absent)
        {
            return Task.FromResult(new UserStore(folder, audit, hashIterations, []));
        }

        string path = folder.PathOf(FileName);
        if (content is null)
        {
            throw new InvalidDataException($"{path} will not open: the data key is not the one it was saved under, or the file was changed.");
        }

        UsersFile file;
        try
        {
            file = JsonSerializer.Deserialize<UsersFile>(content, Json)
                ?? throw new InvalidDataException($"{path} holds no users.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{path} cannot be read: {ex.Message}", ex);
        }

        if (file.SchemaVersion != SchemaVersion)
        {
            throw new InvalidDataException($"{path} is schema version {file.SchemaVersion}; this version of DataRelay reads {SchemaVersion}.");
        }

        return file.Users is { } users && AllWhole(users)
            ? Task.FromResult(new UserStore(folder, audit, hashIterations, users))
            : throw new InvalidDataException($"{path} holds an account without its name, role, grants or stamp, with a name DataRelay refuses, or with a grant or a role its rules refuse.");
    }

    // Every account carries what every later check takes for granted, a name
    // that could have been given to a new account, and a role and grants the
    // hierarchy admits.
    private static bool AllWhole(IReadOnlyList<UserAccount> users) =>
        users.All(user => user is { Name: not null, Grants: not null, Stamp: not null } && IsValidName(user.Name) && RoleHierarchy.Admits(user));

    public UserAccount? Find(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return All.FirstOrDefault(user => Named(user, name));
    }

    // Returns the account only when the password is right. A name nobody has
    // still costs one hash, so the time an answer takes does not tell names
    // that exist from names that do not.
    public UserAccount? SignIn(string name, string password)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(password);

        UserAccount? user = Find(name);
        bool valid = PasswordHasher.Verify(password, user?.PasswordHash ?? _decoyHash);
        return valid ? user : null;
    }

    // The service account a presented key belongs to, and the key's id, if
    // the key is real. A person's account answers to none, whatever the file
    // of the accounts holds: no page would show the key, and no change of
    // password would end it.
    public (UserAccount User, string KeyId)? Authenticate(string key)
    {
        if (!ApiKey.TryParse(key, out string id, out string secret))
        {
            return null;
        }

        foreach (UserAccount user in All.Where(user => user.IsService))
        {
            if (user.Keys?.FirstOrDefault(candidate => candidate.Id == id) is { } found)
            {
                return found.Matches(secret) ? (user, id) : null;
            }
        }

        return null;
    }

    public async Task<UserAccount> AddAsync(string name, string password, Role role, IReadOnlyList<Grant> grants, AuditActor by, CancellationToken ct)
    {
        string trimmed = NameOrRefuse(name);
        PasswordOrRefuse(password);
        IReadOnlyList<Grant> given = AccessOrRefuse(role, grants, service: false);

        return await AddNewAsync(new UserAccount(trimmed, role, given, PasswordHasher.Hash(password, _hashIterations), NewStamp()), by, ct);
    }

    // The first account of an installation, and only while there is none: an
    // owner, the only role that can manage every other. Checked in the same
    // turn as the change: two requests hashing their passwords at the same
    // moment would both have found none before it.
    public async Task<UserAccount> AddFirstAsync(string name, string password, AuditActor by, CancellationToken ct)
    {
        string trimmed = NameOrRefuse(name);
        PasswordOrRefuse(password);

        return await AddNewAsync(new UserAccount(trimmed, Role.Owner, [], PasswordHasher.Hash(password, _hashIterations), NewStamp()), by, ct, first: true);
    }

    // A system rather than a person: no password, so it can never sign in.
    public async Task<UserAccount> AddServiceAsync(string name, Role role, IReadOnlyList<Grant> grants, AuditActor by, CancellationToken ct)
    {
        string trimmed = NameOrRefuse(name);
        IReadOnlyList<Grant> given = AccessOrRefuse(role, grants, service: true);

        return await AddNewAsync(new UserAccount(trimmed, role, given, PasswordHash: null, NewStamp(), Keys: []), by, ct);
    }

    // The key is returned once and never stored: whoever creates it has to
    // hand it over now, or make another.
    public async Task<(string Key, ApiKey Record)> CreateKeyAsync(string name, string? label, AuditActor by, CancellationToken ct)
    {
        (string key, ApiKey record) = ApiKey.Create(string.IsNullOrWhiteSpace(label) ? "key" : label.Trim(), DateTimeOffset.UtcNow);
        await UpdateAsync(
            name,
            by,
            (user, _) => user.IsService
                ? user with { Keys = [.. user.Keys ?? [], record] }
                : throw new AccountRefusedException("users.keysForServicesOnly", "Only service accounts have keys; people sign in."),
            user => new AuditRecord(AuditAction.KeyCreated, by, user.Name, Changes: [KeyChange(record.Id, null, record.Label)]),
            ct);

        return (key, record);
    }

    public Task RevokeKeyAsync(string name, string id, AuditActor by, CancellationToken ct)
    {
        return UpdateAsync(
            name,
            by,
            (user, _) => user.Keys?.Any(key => key.Id == id) == true
                ? user with { Keys = [.. user.Keys.Where(key => key.Id != id)] }
                : throw new AccountRefusedException("users.keyNotFound", $"'{name}' has no key {id}."),
            user => new AuditRecord(AuditAction.KeyRevoked, by, user.Name, Changes: [KeyChange(id, user.Keys?.FirstOrDefault(key => key.Id == id)?.Label, null)]),
            ct);
    }

    // The role, the grants and the password decide access, so changing any of
    // them gives the account a new stamp and ends the sessions it had open.
    public Task<UserAccount> SetAccessAsync(string name, Role role, IReadOnlyList<Grant> grants, AuditActor by, CancellationToken ct)
    {
        return UpdateAsync(
            name,
            by,
            (user, actor) =>
            {
                IReadOnlyList<Grant> given = AccessOrRefuse(user, role, grants, actor!);
                return user with { Role = role, Grants = given, Stamp = NewStamp() };
            },
            user => new AuditRecord(
                AuditAction.RolesChanged, by, user.Name, Changes: AccessChanges(user, user with { Role = role, Grants = Normalized(role, grants) })),
            ct);
    }

    // Whether by manages the account named, and may give it this access:
    // refused as the change itself would be, for whoever has to do something
    // else before the change. The change asks again, on the accounts as they
    // are in its turn.
    public void ManagedOrRefuse(string name, AuditActor by)
    {
        ArgumentNullException.ThrowIfNull(name);
        _ = Managed(All, by, name);
    }

    public void AccessOrRefuse(string name, Role role, IReadOnlyList<Grant> grants, AuditActor by)
    {
        ArgumentNullException.ThrowIfNull(name);
        IReadOnlyList<UserAccount> users = All;
        _ = AccessOrRefuse(Managed(users, by, name), role, grants, ActorIn(users, by));
    }

    private static IReadOnlyList<Grant> AccessOrRefuse(UserAccount user, Role role, IReadOnlyList<Grant> grants, UserAccount actor)
    {
        IReadOnlyList<Grant> given = AccessOrRefuse(role, grants, user.IsService);
        GivenOrRefuse(actor, role);
        return RoleHierarchy.MayBecome(user.Role, role)
            ? given
            : throw new AccountRefusedException("users.roleNeedsNewAccount", $"'{user.Name}' cannot become {role}: whoever managed the account may know its password or hold its keys. Remove it and add it again with that role.");
    }

    // Somebody else's password, set by whoever manages them. The log says
    // that a password was set and by whom; nothing of the password, not even
    // its hash, goes anywhere near it.
    public Task<UserAccount> SetPasswordAsync(string name, string password, AuditActor by, CancellationToken ct)
    {
        PasswordOrRefuse(password);
        return UpdateAsync(name, by, (user, _) => WithPassword(user, password), user => new AuditRecord(AuditAction.PasswordChanged, by, user.Name), ct);
    }

    // An owner's password, set by whoever administers the computer rather
    // than by an account (OwnerRecovery), under an action of its own: in the
    // log it must not pass for one owner helping another.
    public Task<UserAccount> RecoverOwnerAsync(string name, string password, AuditActor by, CancellationToken ct)
    {
        PasswordOrRefuse(password);
        return UpdateAsync(
            name,
            managedBy: null,
            (user, _) => user.Role == Role.Owner ? WithPassword(user, password) : throw NotAnOwner(name),
            user => new AuditRecord(AuditAction.OwnerRecovered, by, user.Name),
            ct);
    }

    // The owner named, or a refusal that names the owners there are.
    public UserAccount OwnerOrRefuse(string name) => Find(name) is { Role: Role.Owner } owner ? owner : throw NotAnOwner(name);

    private AccountRefusedException NotAnOwner(string name) =>
        new("users.notAnOwner", $"'{name}' is not an owner; the owners are: {string.Join(", ", All.Where(user => user.Role == Role.Owner).Select(user => user.Name))}.");

    private UserAccount WithPassword(UserAccount user, string password) =>
        user.IsService
            ? throw new AccountRefusedException("users.servicesHaveNoPassword", "A service account has keys, not a password.")
            : user with { PasswordHash = PasswordHasher.Hash(password, _hashIterations), Stamp = NewStamp() };

    // One's own password, which nobody manages: verified is the account the
    // current one was just checked against. A password somebody else set
    // meanwhile, to put whoever knew the old one out, is not undone by it: the
    // change is refused as with a wrong current password.
    public Task<UserAccount> SetOwnPasswordAsync(UserAccount verified, string password, AuditActor by, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(verified);
        PasswordOrRefuse(password);
        return UpdateAsync(
            verified.Name,
            managedBy: null,
            (user, _) => user.Stamp == verified.Stamp
                ? WithPassword(user, password)
                : throw new AccountRefusedException("access.wrongCredentials", "Wrong name or password."),
            user => new AuditRecord(AuditAction.PasswordChanged, by, user.Name),
            ct);
    }

    // Only the interface's language: nothing about access, so the stamp and
    // the sessions stay as they are.
    public Task SetLanguageAsync(string name, string language, CancellationToken ct)
    {
        if (!Languages.IsSupported(language))
        {
            throw new AccountRefusedException("access.languageUnknown", $"'{language}' is not one of {string.Join(", ", Languages.Supported)}.");
        }

        return UpdateAsync(name, managedBy: null, (user, _) => user with { Language = language }, describe: null, ct);
    }

    // Only how the page moves: nothing about access, as the language.
    public Task SetStillAsync(string name, bool still, CancellationToken ct) =>
        UpdateAsync(name, managedBy: null, (user, _) => user with { Still = still }, describe: null, ct);

    // A new stamp and nothing else: every session the account has open ends,
    // and it signs in again with the same password. Left out of the audit
    // log, which already holds the sign-out that called for it.
    public Task EndSessionsAsync(string name, CancellationToken ct) =>
        UpdateAsync(name, managedBy: null, (user, _) => user with { Stamp = NewStamp() }, describe: null, ct);

    public async Task RemoveAsync(string name, AuditActor by, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(name);

        await ChangeAsync(
            users =>
            {
                UserAccount user = Managed(users, by, name);
                return [.. users.Where(existing => existing != user)];
            },
            users =>
            {
                UserAccount user = Existing(users, name);
                return new AuditRecord(AuditAction.AccountRemoved, by, user.Name, Changes: AccessChanges(user, null));
            },
            ct);
    }

    public void Dispose() => _changes.Dispose();

    // first: the first account, which nobody signed in adds; any other is
    // added by whoever manages accounts of its role.
    private async Task<UserAccount> AddNewAsync(UserAccount account, AuditActor by, CancellationToken ct, bool first = false)
    {
        await ChangeAsync(
            users =>
            {
                if (first && users.Count > 0)
                {
                    throw new AccountRefusedException("access.setupAlreadyDone", "The first account already exists.");
                }

                if (!first)
                {
                    GivenOrRefuse(ActorIn(users, by), account.Role);
                }

                if (users.Any(existing => Named(existing, account.Name)))
                {
                    throw new AccountRefusedException("users.nameTaken", $"There is already a user called '{account.Name}'.");
                }

                return [.. users, account];
            },
            _ => new AuditRecord(
                AuditAction.AccountCreated,
                by,
                account.Name,
                Changes: AccessChanges(null, account),
                Detail: account.IsService ? "service" : null),
            ct);

        return account;
    }

    // managedBy is whoever makes the change, who must manage the account and
    // is handed to update; null for a change no account manages, to one's own
    // or an owner's recovery, which update then receives no actor for.
    // Describe sees the account as it was before the update; null leaves the
    // change out of the audit log.
    private async Task<UserAccount> UpdateAsync(
        string name,
        AuditActor? managedBy,
        Func<UserAccount, UserAccount?, UserAccount> update,
        Func<UserAccount, AuditRecord>? describe,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(name);

        UserAccount? updated = null;
        await ChangeAsync(
            users =>
            {
                UserAccount user = managedBy is null ? Existing(users, name) : Managed(users, managedBy, name);
                updated = update(user, managedBy is null ? null : ActorIn(users, managedBy));
                return [.. users.Select(existing => existing == user ? updated : existing)];
            },
            describe is null ? null : users => describe(Existing(users, name)),
            ct);

        return updated!;
    }

    private async Task ChangeAsync(
        Func<IReadOnlyList<UserAccount>, IReadOnlyList<UserAccount>> change,
        Func<IReadOnlyList<UserAccount>, AuditRecord>? describe,
        CancellationToken ct)
    {
        await _changes.WaitAsync(ct);
        try
        {
            IReadOnlyList<UserAccount> before = _users;
            IReadOnlyList<UserAccount> after = change(before);

            if (describe is null)
            {
                // A preference set to what it already is writes nothing: any
                // account may ask, and every change waits for this turn.
                if (!after.SequenceEqual(before))
                {
                    await SaveAsync(after, ct);
                }
            }
            else
            {
                await _audit.RecordAsync(describe(before), () => SaveAsync(after, CancellationToken.None), ct);
            }
        }
        finally
        {
            _changes.Release();
        }
    }

    // Written whole, beside the real file and moved over it, so a crash
    // mid-save never leaves an installation that nobody can sign in to.
    private Task SaveAsync(IReadOnlyList<UserAccount> users, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        _folder.Write(FileName, FileOf(users));
        Volatile.Write(ref _users, users);
        return Task.CompletedTask;
    }

    // Values are written as JSON, the way station changes are, so the log
    // reads alike whatever it is about. Either account is null when there
    // was none: one added, one removed.
    private static AuditChange[] AccessChanges(UserAccount? before, UserAccount? after) =>
    [
        new("Role", before is null ? null : JsonSerializer.Serialize(before.Role.ToString()), after is null ? null : JsonSerializer.Serialize(after.Role.ToString())),
        new("Grants", GrantsJson(before), GrantsJson(after))
    ];

    private static string? GrantsJson(UserAccount? account) =>
        account is null ? null : JsonSerializer.Serialize(account.Grants.Select(grant => grant.ToString()));

    private static AuditChange KeyChange(string id, string? before, string? after) =>
        new($"Keys[{id}]", before is null ? null : JsonSerializer.Serialize(before), after is null ? null : JsonSerializer.Serialize(after));

    // The account of whoever makes a change, as it is now: one removed or
    // demoted since their request began makes no change.
    private static UserAccount ActorIn(IReadOnlyList<UserAccount> users, AuditActor by) =>
        users.FirstOrDefault(user => by.Name is not null && Named(user, by.Name))
            ?? throw new AccountRefusedException("users.actorGone", "Your account is no longer there.");

    // The account named, when the one who changes it manages it.
    private static UserAccount Managed(IReadOnlyList<UserAccount> users, AuditActor by, string name)
    {
        UserAccount actor = ActorIn(users, by);
        UserAccount user = Existing(users, name);
        return RoleHierarchy.Manages(actor, user)
            ? user
            : throw new AccountRefusedException("users.notManaged", $"You do not manage '{user.Name}': only accounts below your own role, never your own.");
    }

    // A role the actor may give.
    private static void GivenOrRefuse(UserAccount actor, Role role)
    {
        if (!RoleHierarchy.MayGive(actor, role))
        {
            throw new AccountRefusedException("users.roleNotYours", $"You may give only roles below your own; {role} is not.");
        }
    }

    private static UserAccount Existing(IReadOnlyList<UserAccount> users, string name)
    {
        return users.FirstOrDefault(user => Named(user, name))
            ?? throw new AccountRefusedException("users.notFound", $"There is no user called '{name}'.");
    }

    // Names are compared without regard to case, as people type them.
    private static bool Named(UserAccount user, string name) => user.Name.Equals(name, StringComparison.OrdinalIgnoreCase);

    private static string NameOrRefuse(string? name)
    {
        string trimmed = name?.Trim() ?? string.Empty;
        if (!FitsOneLine(trimmed))
        {
            throw new AccountRefusedException("access.nameRequired", $"A name is needed, at most {MaxNameLength} characters on one line.");
        }

        return IsDotSegment(trimmed)
            ? throw new AccountRefusedException("access.nameIsDots", "A name cannot be '.' or '..'.")
            : trimmed;
    }

    // What a new name is held to, asked of every name the file holds as well.
    private static bool IsValidName(string name) =>
        name == name.Trim() && FitsOneLine(name) && !IsDotSegment(name);

    private static bool FitsOneLine(string name) =>
        name.Length is > 0 and <= MaxNameLength && !name.Any(char.IsControl);

    // A name is a segment of the routes' paths (/api/users/{name}), and a URI
    // resolves "." and ".." there: the account could not be reached.
    private static bool IsDotSegment(string name) => name is "." or "..";

    // Length is the only rule, as NIST SP 800-63B advises: composition rules
    // make passwords harder to remember, not harder to guess.
    public static void PasswordOrRefuse([NotNull] string? password)
    {
        if (password is null || password.Length < MinPasswordLength)
        {
            throw new AccountRefusedException(
                "access.passwordTooShort",
                $"A password is at least {MinPasswordLength} characters.",
                new Dictionary<string, object> { ["min"] = MinPasswordLength });
        }
    }

    // The grants an account with this role keeps: each once, and none its
    // role already holds; refused when the role is not one, or does not fit
    // the grants or a service.
    private static IReadOnlyList<Grant> AccessOrRefuse(Role role, IReadOnlyList<Grant> grants, bool service)
    {
        ArgumentNullException.ThrowIfNull(grants);
        if (!Enum.IsDefined(role))
        {
            throw new AccountRefusedException("users.roleRequired", "An account needs a role.");
        }

        if (service && !RoleHierarchy.FitsService(role))
        {
            throw new AccountRefusedException("users.serviceTooHigh", $"A service account is at most an {Role.Administrator}, or an {Role.Auditor}; {role} is neither.");
        }

        Grant? unfit = grants.Cast<Grant?>().FirstOrDefault(grant => !Enum.IsDefined(grant!.Value) || !RoleHierarchy.Fits(role, grant.Value));
        return unfit is { } refused
            ? throw new AccountRefusedException("users.grantDoesNotFit", $"{refused} cannot go to a {role}.")
            : Normalized(role, grants);
    }

    private static IReadOnlyList<Grant> Normalized(Role role, IReadOnlyList<Grant> grants)
    {
        return [.. grants.Distinct().Where(grant => RoleCapabilities.Adds(role, grant))];
    }

    private static string NewStamp() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    private sealed record UsersFile(int SchemaVersion, IReadOnlyList<UserAccount> Users);
}
