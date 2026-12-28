using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Access;

// While no account exists, the first one - the most powerful - can be created
// by whoever gets there first. So it can be created from this machine, or
// from elsewhere only with a one-time code printed in DataRelay's log at
// start, which only someone with access to the machine can read. A restore
// brings accounts of its own instead. Creating the first account and
// restoring each take the gate for as long as they run, so neither starts
// while the other is under way; a restore put in place keeps it shut until
// the next start.
//
// Stations with no account are no fresh installation: the accounts' file was
// taken away, or a copy of the data folder came back without it. Whoever did
// that may be anybody who sits at this computer, and on Windows anybody there
// reads the log too, so there is no code then: only the local channel, which
// the system's administrators and DataRelay's own account open, makes the
// first account or restores (AccountsMissing).
public sealed class SetupGate(UserStore users, bool stationsKept = false)
{
    private const string Restarting = "A restore is in place; DataRelay starts again to put it to use.";

    private const string Busy = "The first account is being created, or a restore put in place; try again in a few seconds.";

    private const int Free = 0;
    private const int Taken = 1;
    private const int Restored = 2;

    private readonly string? _code = users.IsEmpty && !stationsKept ? OneTimeCode.New() : null;
    private int _state;

    public bool Restoring => Volatile.Read(ref _state) == Restored;

    public bool IsOpen => users.IsEmpty && Volatile.Read(ref _state) != Restored;

    public string? Code => IsOpen ? _code : null;

    public bool AccountsMissing => IsOpen && stationsKept;

    // fromHere is from where no code is asked.
    public bool Allows(bool fromHere, string? code) =>
        IsOpen && (fromHere || OneTimeCode.Matches(_code, code));

    // Null when this request may make the first account or restore: no
    // restore in place, no account yet, and from this computer or with the
    // one-time code; over the local channel alone while the accounts are
    // missing. A request that came through a proxy looks local without being
    // so; it needs the code like any other.
    public IResult? WhyClosed(HttpContext context, string? code)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (Restoring)
        {
            return RestartingRefusal();
        }

        if (!IsOpen)
        {
            return AlreadyDone();
        }

        if (Allows(AccountsMissing ? ThisComputer.OverChannel(context) : ThisComputer.Asked(context), code))
        {
            return null;
        }

        return (AccountsMissing
            ? new Refusal("access.setupAccountsMissing", "This DataRelay has stations but no accounts, so it is no new installation: the first account, or a restore, is made only with DataRelay setup, from a terminal opened as administrator on the computer it runs on.")
            : new Refusal("access.setupNeedsCode", "From another computer, the first account needs the one-time code printed in DataRelay's log."))
            .As(StatusCodes.Status403Forbidden);
    }

    // The refusal while the gate is taken by somebody else.
    public IResult TakenRefusal() => Restoring ? RestartingRefusal() : IsOpen ? new Refusal("access.setupBusy", Busy).As(StatusCodes.Status409Conflict) : AlreadyDone();

    private static IResult RestartingRefusal() => new Refusal("firstStart.restarting", Restarting).As(StatusCodes.Status409Conflict);

    private static IResult AlreadyDone() => new Refusal("access.setupAlreadyDone", "The first account already exists.").As(StatusCodes.Status409Conflict);

    // The gate for one first account or one restore; null while the other is
    // under way, or once an account exists. Given back when disposed, unless
    // the restore was put in place meanwhile.
    public IDisposable? TryTake()
    {
        if (Interlocked.CompareExchange(ref _state, Taken, Free) != Free)
        {
            return null;
        }

        if (!users.IsEmpty)
        {
            Volatile.Write(ref _state, Free);
            return null;
        }

        return new Turn(this);
    }

    // The restore is in place: the gate stays shut until the next start.
    public void Restore() => Interlocked.CompareExchange(ref _state, Restored, Taken);

    private sealed class Turn(SetupGate gate) : IDisposable
    {
        public void Dispose() => Interlocked.CompareExchange(ref gate._state, Free, Taken);
    }
}
