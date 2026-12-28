using DataRelay.Engine.Logs;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Credentials;

// Setting a credential, for its route, and removing one, for its route and
// its MCP tool alike. The password goes one way: no answer carries it back, and
// the audit log names the credential, its provider, who changed it and which
// servers, database and login it opened before and opens now. One at a time, so
// each entry says what the one before it left. A station running with the old
// value keeps it until it is restarted.
public sealed class CredentialChanges(
    SealedSecrets secrets,
    PieceCatalog catalog,
    CredentialRegister register,
    AuditLog audit,
    LogAliases aliases) : IDisposable
{
    private readonly SemaphoreSlim _turn = new(1, 1);

    public void Dispose() => _turn.Dispose();

    public async Task<Reply> SetAsync(string name, TypedConnection typed, AuditActor actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(typed);
        if (Refused(name) is { } refused)
        {
            return refused;
        }

        if (secrets.KeyState.WillNotOpen)
        {
            return Reply.No(
                new Refusal("credentials.keyUnreadable", "The key that encrypts the credentials will not open here; restarting DataRelay offers to start over on this computer."),
                StatusCodes.Status409Conflict);
        }

        if (typed.Read(catalog, out Reply? none) is not (var chosen, var secret))
        {
            return none!;
        }

        await _turn.WaitAsync(ct);
        try
        {
            await audit.RecordAsync(
                new AuditRecord(AuditAction.CredentialSet, actor, name.ToUpperInvariant(), Detail: chosen.Name, Changes: Changes(Kept(name), new Credential(chosen.Name, secret))),
                () =>
                {
                    aliases.Know(chosen.Format.NamesIn(secret));
                    secrets.Save(name, new Credential(chosen.Name, secret));
                    return Task.CompletedTask;
                },
                ct);
        }
        finally
        {
            _turn.Release();
        }

        return Reply.Ok(await register.ListAsync(ct));
    }

    public async Task<Reply> RemoveAsync(string name, AuditActor actor, CancellationToken ct)
    {
        if (Refused(name) is { } refused)
        {
            return refused;
        }

        await _turn.WaitAsync(ct);
        try
        {
            if (secrets.StateOf(name) == SealedState.Absent)
            {
                return Reply.No(new Refusal("credentials.notFound", "No such credential is kept."), StatusCodes.Status404NotFound);
            }

            await audit.RecordAsync(
                new AuditRecord(AuditAction.CredentialRemoved, actor, name.ToUpperInvariant(), Changes: Changes(Kept(name), null)),
                () =>
                {
                    secrets.Remove(name);
                    return Task.CompletedTask;
                },
                ct);
        }
        finally
        {
            _turn.Release();
        }

        return Reply.Ok(await register.ListAsync(ct));
    }

    // Null for none, or one that will not open.
    private Credential? Kept(string name) => secrets.Open(name).Value;

    // Null when only the password changed, or nothing did. What a connection
    // holds besides its parts and its standby server is said to be there, or
    // to have changed, and never quoted, since a password could be in it under
    // a name nobody expects.
    private AuditChange[]? Changes(Credential? kept, Credential? set)
    {
        ConnectionReading? before = Reading(kept);
        ConnectionReading? after = Reading(set);
        bool otherOptions = before is { HoldsMore: true } && after is { HoldsMore: true }
            && (kept!.Provider != set!.Provider || !catalog.Provider(set.Provider)!.Format.SameOptions(kept.Connection, set.Connection));
        AuditChange[] all =
        [
            new AuditChange("server", before?.Parts.Server, after?.Parts.Server),
            new AuditChange("standbyServer", before?.StandbyServer, after?.StandbyServer),
            new AuditChange("database", before?.Parts.Database, after?.Parts.Database),
            new AuditChange("login", before?.Parts.Login, after?.Parts.Login),
            new AuditChange("trustCertificate", Said(before?.Parts.TrustCertificate), Said(after?.Parts.TrustCertificate)),
            new AuditChange("otherSettings", Said(before?.HoldsMore), otherOptions ? "changed" : Said(after?.HoldsMore)),
        ];
        AuditChange[] changed = [.. all.Where(each => each.Before != each.After)];
        return changed.Length == 0 ? null : changed;
    }

    private ConnectionReading? Reading(Credential? credential) =>
        credential is null ? null : catalog.Provider(credential.Provider)?.Format.Read(credential.Connection);

    private static string? Said(bool? value) => value switch { null => null, true => "true", false => "false" };

    private static Reply? Refused(string name)
    {
        return SealedSecrets.IsValidName(name)
            ? null
            : Reply.No(
                new Refusal("credentials.nameInvalid", "A credential's name holds only letters, digits and underscores."),
                StatusCodes.Status400BadRequest);
    }
}
