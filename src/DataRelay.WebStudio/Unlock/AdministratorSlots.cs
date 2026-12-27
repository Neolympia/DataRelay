using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Unlock;

// While the data key is under passwords, each administrator's slot follows
// their account. A sign-in is the only moment DataRelay knows a password, so
// it gives the slot an administrator lacks, or holds under another password: a
// restore brings back passwords of before, and leaves the slots as they are
// when none of them would still hold. A role taken away, an account
// removed or a password set by somebody else takes the slot away: a slot
// under a password its owner no longer has, or held by somebody who is no
// longer an administrator, would unlock the plant for the wrong person. The
// last slot is never taken away, or nobody could unlock at the next start.
//
// One turn at a time: a sign-in read before a change by somebody else would
// otherwise give a slot under the old password, or to an account no longer
// there, after the change took the slot away.
public sealed class AdministratorSlots(KeyPasswords passwords, UserStore users, AuditLog audit) : IAdministratorSlots, IDisposable
{
    private readonly SemaphoreSlim _turn = new(1, 1);

    // The first start's choice of a password at every restart, once the first
    // account exists: its slot is the first. False when the key could not be
    // kept anew, which the log holds as the change's failure; the account
    // stays, and the passwords can be turned on from the settings.
    public async Task<bool> TurnOnAtFirstStartAsync(UserAccount user, Secret password, AuditActor by, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(password);
        try
        {
            await audit.RecordAsync(new AuditRecord(AuditAction.KeyPasswordsOn, by, user.Name), () =>
            {
                passwords.TurnOn(user.Name, password);
                return Task.CompletedTask;
            }, ct);
            return true;
        }
        catch (Exception e) when (KeyPasswords.IsKeyFault(e))
        {
            return false;
        }
    }

    // The passwords turned on by who has just typed theirs again, under the
    // turn and only for the account as it was verified: its slot is the first,
    // and one of an account removed, or given another password, meanwhile
    // would unlock the plant for the wrong person. False when it is no longer
    // that account; a key that cannot be kept anew throws.
    public async Task<bool> TryTurnOnAsync(UserAccount verified, Secret password, AuditActor by, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(verified);
        ArgumentNullException.ThrowIfNull(password);
        await _turn.WaitAsync(ct);
        try
        {
            if (users.Find(verified.Name) is not { HoldsKeySlot: true } now || now.Stamp != verified.Stamp)
            {
                return false;
            }

            await audit.RecordAsync(new AuditRecord(AuditAction.KeyPasswordsOn, by, now.Name), () =>
            {
                passwords.TurnOn(now.Name, password);
                return Task.CompletedTask;
            }, ct);
            return true;
        }
        finally
        {
            _turn.Release();
        }
    }

    // The passwords turned off by who has just typed theirs again, as
    // TryTurnOnAsync: an account removed, or given another password, while
    // its old one was being checked no longer decides how the key is kept.
    public async Task<bool> TryTurnOffAsync(UserAccount verified, AuditActor by, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(verified);
        await _turn.WaitAsync(ct);
        try
        {
            if (users.Find(verified.Name) is not { HoldsKeySlot: true } now || now.Stamp != verified.Stamp)
            {
                return false;
            }

            await audit.RecordAsync(new AuditRecord(AuditAction.KeyPasswordsOff, by), () =>
            {
                passwords.TurnOff();
                return Task.CompletedTask;
            }, ct);
            return true;
        }
        finally
        {
            _turn.Release();
        }
    }

    // The names among names that hold a slot, for the users' page; null when
    // the passwords are off or the key's file cannot be read just now.
    public IReadOnlySet<string>? HoldersAmong(IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        try
        {
            return passwords.HoldersAmong(names);
        }
        catch (IOException)
        {
            return null;
        }
    }

    // Only for the account as it still is: there, with the same stamp, which
    // changes with every password or role set since the sign-in read it. A
    // slot that cannot be written does not refuse the sign-in: the log holds
    // the failure, the next sign-in tries again, and the users' page shows
    // who still lacks one. Nothing goes to the process logs, which would
    // carry the name in plain text.
    public async Task GiveAtSignInAsync(UserAccount user, Secret password, AuditActor by, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(password);
        if (!user.HoldsKeySlot)
        {
            return;
        }

        await _turn.WaitAsync(ct);
        try
        {
            string[] holders = [.. users.All.Where(each => each.HoldsKeySlot).Select(each => each.Name)];
            if (users.Find(user.Name) is not { } now || now.Stamp != user.Stamp || passwords.Fits(now.Name, password, holders))
            {
                return;
            }

            await audit.RecordAsync(new AuditRecord(AuditAction.KeySlotGiven, by, now.Name), () =>
            {
                passwords.Give(now.Name, password, holders);
                return Task.CompletedTask;
            }, ct);
        }
        catch (Exception e) when (KeyPasswords.IsKeyFault(e))
        {
            // Recorded as the change's failure when it got that far.
        }
        finally
        {
            _turn.Release();
        }
    }

    // change, to the account named, with its slot taken away first; when
    // change fails, the key's file goes back as it was, so a refused change
    // leaves the slot. Refused before change when name holds the last slot
    // (409), or when the key's file cannot be read or written (503), since
    // one that cannot be read may hold the slot all the same.
    public async Task<Reply> TakeAwayAroundAsync(string name, AuditActor by, Func<Task<Reply>> change, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(change);
        await _turn.WaitAsync(ct);
        try
        {
            if (users.Find(name) is not { } account)
            {
                return await change();
            }

            bool holds;
            try
            {
                holds = passwords.HoldersAmong([account.Name]) is { Count: 1 };
                if (holds && passwords.OneSlotLeft())
                {
                    return LastSlot(account.Name);
                }
            }
            catch (Exception e) when (KeyPasswords.IsKeyFault(e))
            {
                return KeyPasswords.NotChanged();
            }

            return holds ? await TakeAwayThenAsync(account.Name, by, change, ct) : await change();
        }
        finally
        {
            _turn.Release();
        }
    }

    // change to one's own password, with one's slot written anew under it
    // first; when change fails, the key's file goes back as it was. Refused
    // with 503 when the file cannot be read or written: a password changed
    // while its slot could not follow would leave the next start on the old
    // one. It writes no entry of its own: the rewrite is part of the
    // password change, whose entry (and ChangeFailed after it) the change
    // writes, and a rewrite refused before it has changed nothing.
    public async Task<Reply> RewriteAroundAsync(string name, Secret password, Func<Task<Reply>> change, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(password);
        ArgumentNullException.ThrowIfNull(change);
        await _turn.WaitAsync(ct);
        try
        {
            if (passwords.TryPasswordChanged(name, password) is not { } rewritten)
            {
                return KeyPasswords.NotChanged();
            }

            return await UndoneOnFailureAsync(rewritten, change);
        }
        finally
        {
            _turn.Release();
        }
    }

    public IResult? WhyNotHere(HttpContext context) => passwords.WhyNotHere(context);

    public void Dispose() => _turn.Dispose();

    private async Task<Reply> TakeAwayThenAsync(string name, AuditActor by, Func<Task<Reply>> change, CancellationToken ct)
    {
        bool taken = false;
        try
        {
            return await audit.RecordAsync(new AuditRecord(AuditAction.KeySlotTakenAway, by, name), async () =>
            {
                KeyFileChange takenAway = passwords.TakeAway(name);
                taken = true;
                Reply reply = await UndoneOnFailureAsync(takenAway, change);
                return reply.Failed ? throw new RefusedChangeException(reply) : reply;
            }, ct);
        }
        catch (RefusedChangeException refused)
        {
            return refused.Reply;
        }
        catch (LastSlotException)
        {
            return LastSlot(name);
        }
        catch (Exception e) when (!taken && KeyPasswords.IsKeyFault(e))
        {
            return KeyPasswords.NotChanged();
        }
    }

    // A change fails by throwing or by answering a refusal; either way the
    // key's file goes back. If even the undoing fails, the slot stays as
    // change left it, and the change's own failure is the one worth
    // reporting.
    private async Task<Reply> UndoneOnFailureAsync(KeyFileChange done, Func<Task<Reply>> change)
    {
        Reply reply;
        try
        {
            reply = await change();
        }
        catch
        {
            UndoQuietly(done);
            throw;
        }

        if (reply.Failed)
        {
            UndoQuietly(done);
        }

        return reply;
    }

    private void UndoQuietly(KeyFileChange done)
    {
        try
        {
            passwords.Undo(done);
        }
        catch (Exception e) when (KeyPasswords.IsKeyFault(e))
        {
            // The change's failure is the one that goes on.
        }
    }

    private static Reply LastSlot(string name) =>
        Reply.No(
            new Refusal("keyPasswords.lastSlot", $"'{name}' is the only administrator whose password unlocks the data key: another administrator signs in first, or the passwords are turned off."),
            StatusCodes.Status409Conflict);
}
