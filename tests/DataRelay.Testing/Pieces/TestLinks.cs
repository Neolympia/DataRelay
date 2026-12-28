using DataRelay.Engine.Pieces;

namespace DataRelay.Testing;

// What a probe hears on every cable, as a test says, or what keeps it off
// them; the cables it listened on are kept.
public sealed class TestLinks(ProbeObstacle? obstacle, params FoundDevice[] devices) : ILinkProbing
{
    private readonly Lock _gate = new();
    private readonly List<string> _heard = [];

    public TimeSpan Wait => TimeSpan.FromSeconds(30);

    public IReadOnlyList<string> Heard
    {
        get
        {
            lock (_gate)
            {
                return [.. _heard];
            }
        }
    }

    // Whether it stopped at the most it keeps.
    public bool LeftOut { get; init; }

    // Thrown when asked what keeps it off the cables.
    public Exception? Fault { get; init; }

    public ProbeObstacle? Obstacle() => Fault is null ? obstacle : throw Fault;

    public Task<HeardDevices> OnAsync(ProbeLink link, IReadOnlyDictionary<string, string> fields, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(link);
        lock (_gate)
        {
            _heard.Add(link.Interface);
        }

        return Task.FromResult(new HeardDevices(devices, LeftOut));
    }
}
