namespace DataRelay.WebStudio.Common;

// A connection that came over the local channel, set by the channel's
// listener and nowhere else, so no header can pass for it. Account is the
// system account at the other end where the system tells it (the client of
// a named pipe, the uid of a socket's peer on Linux), null where it does
// not; it is read once, when first asked.
public sealed class ChannelConnection(Func<string?> account)
{
    private readonly Lazy<string?> _account = new(account);

    private string? Account => _account.Value;

    // What the audit log shows in place of an address.
    public string Origin => Account is null ? "local channel" : $"local channel, {Account}";
}
