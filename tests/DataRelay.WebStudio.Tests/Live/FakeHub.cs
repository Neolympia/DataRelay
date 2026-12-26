using System.Collections.Concurrent;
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

    public FakeProxy To(string connectionId) => _clients.To(connectionId);

    private sealed class FakeClients : IHubClients
    {
        private readonly ConcurrentDictionary<string, FakeProxy> _each = new(StringComparer.Ordinal);

        public FakeProxy To(string connectionId) => _each.GetOrAdd(connectionId, _ => new FakeProxy());

        public ISingleClientProxy Client(string connectionId) => To(connectionId);

        IClientProxy IHubClients<IClientProxy>.Client(string connectionId) => To(connectionId);

        public IClientProxy All => throw new NotSupportedException();

        public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();

        public IClientProxy Clients(IReadOnlyList<string> connectionIds) => throw new NotSupportedException();

        public IClientProxy Group(string groupName) => throw new NotSupportedException();

        public IClientProxy Groups(IReadOnlyList<string> groupNames) => throw new NotSupportedException();

        public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();

        public IClientProxy User(string userId) => throw new NotSupportedException();

        public IClientProxy Users(IReadOnlyList<string> userIds) => throw new NotSupportedException();
    }
}

// Reads: a message sent is taken once this ends, as one to a browser that has
// stopped reading is not.
public sealed class FakeProxy : ISingleClientProxy
{
    public Task Reads { get; set; } = Task.CompletedTask;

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

        return Reads;
    }

    public Task<T> InvokeCoreAsync<T>(string method, object?[] args, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("The dashboard is told things; it is never asked.");
}
