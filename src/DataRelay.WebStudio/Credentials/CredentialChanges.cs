using DataRelay.Engine.Logs;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Credentials;

// Setting a credential, for its route, and removing one, for its route and
// its MCP tool alike. The password goes one way: no answer carries it back, and
// the audit log names the credential, its provider and who changed it. A
// station running with the old value keeps it until it is restarted.
public sealed class CredentialChanges(
    SealedSecrets secrets,
    PieceCatalog catalog,
    CredentialRegister register,
    AuditLog audit,
    LogAliases aliases)
{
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

        await audit.RecordAsync(
            new AuditRecord(AuditAction.CredentialSet, actor, name.ToUpperInvariant(), Detail: chosen.Name),
            () =>
            {
                aliases.Know(chosen.Format.NamesIn(secret));
                secrets.Save(name, new Credential(chosen.Name, secret));
                return Task.CompletedTask;
            },
            ct);
        return Reply.Ok(await register.ListAsync(ct));
    }

    public async Task<Reply> RemoveAsync(string name, AuditActor actor, CancellationToken ct)
    {
        if (Refused(name) is { } refused)
        {
            return refused;
        }

        if (secrets.StateOf(name) == SealedState.Absent)
        {
            return Reply.No(new Refusal("credentials.notFound", "No such credential is kept."), StatusCodes.Status404NotFound);
        }

        await audit.RecordAsync(
            new AuditRecord(AuditAction.CredentialRemoved, actor, name.ToUpperInvariant()),
            () =>
            {
                secrets.Remove(name);
                return Task.CompletedTask;
            },
            ct);
        return Reply.Ok(await register.ListAsync(ct));
    }

    private static Reply? Refused(string name)
    {
        return SealedSecrets.IsValidName(name)
            ? null
            : Reply.No(
                new Refusal("credentials.nameInvalid", "A credential's name holds only letters, digits and underscores."),
                StatusCodes.Status400BadRequest);
    }
}
