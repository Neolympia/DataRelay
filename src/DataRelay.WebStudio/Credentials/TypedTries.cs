using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Credentials;

// Holds back the connections typed and tried: how many are under way, since
// each may keep a driver busy for the whole wait, and how many logins one
// account has had refused, since the answer tells a guessed password from a
// wrong one. A try that works clears nothing: a guesser with a login of their
// own would use it to carry on. Counted in memory: a restart is an
// administrator's act. Waits are timed apart from the computer's clock, which
// put back would lengthen them.
public sealed class TypedTries(TimeProvider time)
{
    public const int MostUnderWay = 4;
    public const int RefusedLogins = 5;

    private readonly Lock _lock = new();
    private readonly Dictionary<string, Count> _refused = new(StringComparer.OrdinalIgnoreCase);
    private int _underWay;

    // Null when the try may begin, and Leave then has to follow.
    public Reply? Enter(string account)
    {
        lock (_lock)
        {
            TimeSpan now = Now;
            if (_refused.TryGetValue(account, out Count count) && count.LockedUntil > now)
            {
                int seconds = Refusal.WaitSeconds(count.LockedUntil - now);
                return Reply.No(
                    new Refusal("credentials.triesShut", $"Too many logins refused; try again in {seconds} s.", new Dictionary<string, object> { ["seconds"] = seconds }),
                    StatusCodes.Status429TooManyRequests);
            }

            if (_underWay >= MostUnderWay)
            {
                return Reply.No(
                    new Refusal("credentials.triesBusy", "Other connections are being tried; try again in a few seconds."),
                    StatusCodes.Status429TooManyRequests);
            }

            _underWay++;
            return null;
        }
    }

    public void Leave(string account, bool loginRefused)
    {
        lock (_lock)
        {
            _underWay--;
            if (!loginRefused)
            {
                return;
            }

            TimeSpan now = Now;
            foreach (string forgotten in _refused.Where(each => each.Value.ForgottenAt <= now).Select(each => each.Key).ToArray())
            {
                _refused.Remove(forgotten);
            }

            int wrong = _refused.GetValueOrDefault(account).Wrong + 1;
            TimeSpan until = now + (WrongPasswordWait.After(wrong, RefusedLogins) ?? TimeSpan.Zero);
            _refused[account] = new Count(wrong, until, until + (WrongPasswordWait.Longest * 2));
        }
    }

    private TimeSpan Now => time.GetElapsedTime(0);

    private readonly record struct Count(int Wrong, TimeSpan LockedUntil, TimeSpan ForgottenAt);
}
