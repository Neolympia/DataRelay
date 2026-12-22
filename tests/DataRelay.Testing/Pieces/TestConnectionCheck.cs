using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;

namespace DataRelay.Testing;

// The test provider's databases, which answer as Answering says; until a test
// says otherwise every one is online. Asked holds each connection asked for.
public sealed class TestConnectionCheck : IConnectionCheck
{
    private readonly Lock _lock = new();
    private readonly List<string> _asked = [];

    public Func<Secret, CancellationToken, Task<ConnectionAnswer>> Answering { get; set; } =
        (_, _) => Task.FromResult(new ConnectionAnswer(ConnectionStanding.Online));

    public IReadOnlyList<string> Asked
    {
        get
        {
            lock (_lock)
            {
                return [.. _asked];
            }
        }
    }

    public Task<ConnectionAnswer> AskAsync(Secret connection, CancellationToken ct)
    {
        lock (_lock)
        {
            _asked.Add(connection.Reveal());
        }

        return Answering(connection, ct);
    }
}
