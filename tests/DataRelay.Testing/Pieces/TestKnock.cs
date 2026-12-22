using System.Net;
using DataRelay.Engine.Pieces;

namespace DataRelay.Testing;

// A protocol's server that answers at the addresses a test says, offering
// what Offers holds; the addresses it was asked are kept.
public sealed class TestKnock(params IPAddress[] answering) : IPlcKnock
{
    public const int Port = 4242;

    private readonly Lock _gate = new();
    private readonly List<IPAddress> _knocked = [];

    public TimeSpan Wait => TimeSpan.FromSeconds(30);

    public IReadOnlyDictionary<string, IReadOnlyList<string>> Offers { get; init; } = new Dictionary<string, IReadOnlyList<string>>();

    public IReadOnlyList<IPAddress> Knocked
    {
        get
        {
            lock (_gate)
            {
                return [.. _knocked];
            }
        }
    }

    public Task<KnockAnswer?> KnockAsync(string address, CancellationToken ct)
    {
        IPAddress asked = IPAddress.Parse(address);
        lock (_gate)
        {
            _knocked.Add(asked);
        }

        return Task.FromResult(answering.Contains(asked) ? new KnockAnswer(Port, Offers) : null);
    }
}
