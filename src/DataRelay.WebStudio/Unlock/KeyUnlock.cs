using System.Security.Cryptography;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Unlock;

// Unlocking a data key kept under the administrators' passwords, from the page
// or the local channel, whichever answers first; the start goes on once Done
// completes.
//
// Wrong answers are counted in memory: the files that could keep them are
// sealed under the very key. After AllowedFailures in a row each further one
// shuts the door for a while, doubling up to MaxWait, so guessing is slow while
// a mistyped password costs a minute. A restart clears the count, but whoever
// can restart the service needs no guessing. One door for the page and the
// local channel: the page tries a password only with the code from the data
// folder (UnlockEndpoints), so whoever can shut it is somebody who could
// read that folder, as on the channel.
public sealed class KeyUnlock(DataSeal seal, SlotKeeper keeper, KeySlots slots, TimeProvider clock) : IDisposable
{
    public const int AllowedFailures = 5;

    public static readonly TimeSpan FirstWait = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan MaxWait = TimeSpan.FromMinutes(15);

    private readonly OneAtATime _turn = new();
    private readonly Lock _counting = new();
    private readonly TaskCompletionSource<Unlocked> _done = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Changed only under _counting.
    private int _failures;
    private DateTimeOffset _shutUntil = DateTimeOffset.MinValue;

    public Task<Unlocked> Done => _done.Task;

    public DataSeal Seal => seal;

    public void Dispose() => _turn.Dispose();

    // How long the door stays shut, or null when an answer may be tried.
    public TimeSpan? ShutFor()
    {
        lock (_counting)
        {
            DateTimeOffset now = clock.GetUtcNow();
            return _shutUntil > now ? _shutUntil - now : null;
        }
    }

    // A name or a password missing is a wrong answer, refused and counted as
    // one: the refusal tells nothing a wrong password would not.
    public UnlockOutcome TryUnlock(string? name, Secret? password, UnlockWay way)
    {
        if (Done.IsCompleted)
        {
            return UnlockOutcome.AlreadyUnlocked;
        }

        if (ShutFor() is not null)
        {
            return UnlockOutcome.Shut;
        }

        using IDisposable? turn = _turn.TryTake();
        if (turn is null)
        {
            return UnlockOutcome.Busy;
        }

        if (KeyFile.Read(seal) is not { } file)
        {
            return UnlockOutcome.OutOfReach;
        }

        // The page may be writing its own entry for this copy at this very
        // moment; the log then holds the restore twice, rather than never.
        if (OpenedIfPutBack(file, new Unlocked.ByKeyCopyUnrecorded()))
        {
            return UnlockOutcome.AlreadyUnlocked;
        }

        KeySlots.Opened? opened = string.IsNullOrWhiteSpace(name) || password is null ? null : slots.Open(file, name, password);
        if (opened is null)
        {
            Failed();
            return UnlockOutcome.Refused;
        }

        try
        {
            keeper.Hold(opened.Key);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(opened.Key);
        }

        Opened(new Unlocked.ByPassword(opened.Name, way, FailuresSoFar()));
        return UnlockOutcome.Unlocked;
    }

    private void Opened(Unlocked unlocked) => _done.TrySetResult(unlocked);

    // A key back under the system's protection, from a key copy, opens by
    // itself: the start goes on with no name. True when it did. This one
    // follows a copy whose entry in the audit log was written.
    public bool OpenedByKeyCopy() => OpenedIfPutBack(new Unlocked.ByKeyCopy());

    // The same after a fault on the way, when the entry may not have been
    // written: the start writes one.
    public bool OpenedByKeyCopyUnrecorded() => OpenedIfPutBack(new Unlocked.ByKeyCopyUnrecorded());

    private bool OpenedIfPutBack(Unlocked unlocked) => KeyFile.Read(seal) is { } file && OpenedIfPutBack(file, unlocked);

    private bool OpenedIfPutBack(byte[] file, Unlocked unlocked)
    {
        if (KeySlots.Carries(file) || seal.KeyState != DataKeyState.Usable)
        {
            return false;
        }

        Opened(unlocked);
        return true;
    }

    // Every wrong answer, whichever way it came: the audit log tells how many
    // preceded the right one.
    public int FailuresSoFar()
    {
        lock (_counting)
        {
            return _failures;
        }
    }

    private void Failed()
    {
        lock (_counting)
        {
            _failures++;
            int beyond = _failures - AllowedFailures;
            if (beyond >= 0)
            {
                double minutes = Math.Min(FirstWait.TotalMinutes * Math.Pow(2, beyond), MaxWait.TotalMinutes);
                _shutUntil = clock.GetUtcNow() + TimeSpan.FromMinutes(minutes);
            }
        }
    }
}
