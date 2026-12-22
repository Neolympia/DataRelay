using Microsoft.AspNetCore.SignalR;

namespace DataRelay.WebStudio.Tests.Live;

// A hub that records what was pushed instead of sending it anywhere. Enough
// to tell whether the broadcaster is quiet when it should be and talking when
// it should be, which is the only behaviour worth pinning down.
public sealed class FakeHub<THub> : IHubContext<THub>
    where THub : Hub
{
    private readonly FakeClients _clients = new();

    public IHubClients Clients => _clients;

    public IGroupManager Groups => throw new NotSupportedException("The dashboard does not use groups.");

    public IReadOnlyList<object?[]> Sent => _clients.Everyone.Sent;

    private sealed class FakeClients : IHubClients
    {
        public FakeProxy Everyone { get; } = new();

        public IClientProxy All => Everyone;

        public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => Everyone;

        public ISingleClientProxy Client(string connectionId) => throw new NotSupportedException();

        IClientProxy IHubClients<IClientProxy>.Client(string connectionId) => Everyone;

        public IClientProxy Clients(IReadOnlyList<string> connectionIds) => Everyone;

        public IClientProxy Group(string groupName) => Everyone;

        public IClientProxy Groups(IReadOnlyList<string> groupNames) => Everyone;

        public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => Everyone;

        public IClientProxy User(string userId) => Everyone;

        public IClientProxy Users(IReadOnlyList<string> userIds) => Everyone;
    }
}

public sealed class FakeProxy : IClientProxy
{
    private readonly List<object?[]> _sent = [];
    private readonly object _gate = new();

    public IReadOnlyList<object?[]> Sent
    {
        get
        {
            lock (_gate)
            {
                return [.. _sent];
            }
        }
    }

    public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);

        lock (_gate)
        {
            _sent.Add([method, .. args]);
        }

        return Task.CompletedTask;
    }
}
