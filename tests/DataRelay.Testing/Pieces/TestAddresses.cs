using System.Net;
using DataRelay.Engine.Pieces;

namespace DataRelay.Testing;

// What a probe finds at each address, as a test says; the fields it was
// asked with and the addresses it was asked are kept.
public sealed class TestAddresses(Func<IPAddress, CancellationToken, Task<IReadOnlyList<FoundDevice>>> at, TimeSpan? wait = null) : IAddressProbing
{
    private readonly Lock _gate = new();
    private readonly List<IPAddress> _asked = [];

    public TestAddresses(params FoundDevice[] devices)
        : this((address, _) => Task.FromResult<IReadOnlyList<FoundDevice>>([.. devices.Where(device => address.Equals(device.Address))]))
    {
    }

    public TimeSpan Wait => wait ?? TimeSpan.FromSeconds(30);

    public IReadOnlyList<IPAddress> Asked
    {
        get
        {
            lock (_gate)
            {
                return [.. _asked];
            }
        }
    }

    public IReadOnlyDictionary<string, string>? Fields { get; private set; }

    public Task<IReadOnlyList<FoundDevice>> AtAsync(IPAddress address, IReadOnlyDictionary<string, string> fields, CancellationToken ct)
    {
        lock (_gate)
        {
            _asked.Add(address);
            Fields = fields;
        }

        return at(address, ct);
    }
}
