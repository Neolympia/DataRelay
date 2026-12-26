using System.Security.Claims;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;

namespace DataRelay.WebStudio.Tests.Live;

// One browser that has just connected, for the hub's own greeting.
public sealed class FakeCaller : ISingleClientProxy
{
    private readonly List<object?[]> _sent = [];

    public IReadOnlyList<object?[]> Sent => _sent;

    public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        _sent.Add([method, .. args]);
        return Task.CompletedTask;
    }

    public Task<T> InvokeCoreAsync<T>(string method, object?[] args, CancellationToken cancellationToken = default)
    {
        throw new NotSupportedException("The dashboard is told things; it is never asked.");
    }
}

// The caller-aware side of a hub. Only Caller is ever used: the broadcaster
// is what talks to everybody.
public sealed class FakeCallerClients(FakeCaller caller) : IHubCallerClients
{
    public ISingleClientProxy Caller => caller;

    IClientProxy IHubCallerClients<IClientProxy>.Caller => caller;

    public IClientProxy Others => throw new NotSupportedException();

    public IClientProxy All => throw new NotSupportedException();

    public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();

    public ISingleClientProxy Client(string connectionId) => caller;

    IClientProxy IHubClients<IClientProxy>.Client(string connectionId) => throw new NotSupportedException();

    public IClientProxy Clients(IReadOnlyList<string> connectionIds) => throw new NotSupportedException();

    public IClientProxy Group(string groupName) => throw new NotSupportedException();

    public IClientProxy Groups(IReadOnlyList<string> groupNames) => throw new NotSupportedException();

    public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) =>
        throw new NotSupportedException();

    public IClientProxy OthersInGroup(string groupName) => throw new NotSupportedException();

    public IClientProxy User(string userId) => throw new NotSupportedException();

    public IClientProxy Users(IReadOnlyList<string> userIds) => throw new NotSupportedException();
}

// The connection a hub call runs for, of nobody signed in unless the test
// says who.
public sealed class FakeCallerContext(ClaimsPrincipal? user = null) : HubCallerContext
{
    public override string ConnectionId { get; } = Guid.NewGuid().ToString("N");

    public override string? UserIdentifier => null;

    public override ClaimsPrincipal? User => user;

    public override IDictionary<object, object?> Items { get; } = new Dictionary<object, object?>();

    public override IFeatureCollection Features { get; } = new FeatureCollection();

    public override CancellationToken ConnectionAborted => CancellationToken.None;

    public bool Aborted { get; private set; }

    public override void Abort() => Aborted = true;
}
