using System.Net;

namespace DataRelay.Engine.Pieces;

// Asking one address, over the protocols every system lets a program use,
// so routers carry it. A cancellation comes out as one: Wait says how long
// one address may take, the caller enforces it, and a wait that ran out is
// not an answer.
public interface IAddressProbing
{
    TimeSpan Wait { get; }

    // The device at the address, and those it says are its neighbours: none
    // when nothing there is recognised. Fields hold what a person typed for
    // the search, by the keys of the probe's fields.
    Task<IReadOnlyList<FoundDevice>> AtAsync(IPAddress address, IReadOnlyDictionary<string, string> fields, CancellationToken ct);
}
