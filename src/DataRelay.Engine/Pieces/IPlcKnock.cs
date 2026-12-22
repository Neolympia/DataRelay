namespace DataRelay.Engine.Pieces;

// Whether a server of this protocol answers at an address, and what it
// offers: asked by the search of devices wherever a probe recognised one,
// and for an address a person typed for a new station. It never opens a
// session, accepts no certificate and writes nothing. A cancellation comes
// out as one: Wait says how long one address may take, the caller enforces
// it, and a wait that ran out is not an answer.
public interface IPlcKnock
{
    TimeSpan Wait { get; }

    // The address as the protocol's address field takes it, completed as a
    // new station's is; null when none of this protocol answers there.
    Task<KnockAnswer?> KnockAsync(string address, CancellationToken ct);
}
