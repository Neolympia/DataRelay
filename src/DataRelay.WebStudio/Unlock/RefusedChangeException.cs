using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Unlock;

// A change around a slot that answered with a refusal instead of throwing:
// thrown inside the audit's record of the slot taken away, so the log says
// that change failed, and caught right outside it to answer the refusal.
internal sealed class RefusedChangeException(Reply reply)
    : Exception(reply.Refusal?.Message ?? $"The change was refused with status {reply.Status}.")
{
    public Reply Reply { get; } = reply;
}
