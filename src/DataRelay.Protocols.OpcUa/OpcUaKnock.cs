using DataRelay.Engine.Pieces;
using Opc.Ua;

namespace DataRelay.Protocols.OpcUa;

// Whether an OPC UA server answers at an address, and with which policies a
// station could connect to it: a GetEndpoints request, which every server
// answers before any session and with no certificate exchanged, so a port
// that is merely open, or a server of something else, is no answer. A
// server that lists endpoints, none of them one a station could use, still
// answered: it offers no policy.
internal sealed class OpcUaKnock(OpcUaClient client) : IPlcKnock
{
    // On a plant network a server lists its endpoints in milliseconds; a
    // search asks every device it recognises, so one that keeps silent costs
    // no more than this.
    public TimeSpan Wait { get; } = TimeSpan.FromSeconds(2);

    public async Task<KnockAnswer?> KnockAsync(string address, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(address);

        if (!Uri.TryCreate(OpcUaAddress.Completed(address), UriKind.Absolute, out Uri? endpoint) || endpoint.Scheme != OpcUaProtocol.Scheme)
        {
            return null;
        }

        EndpointConfiguration configuration = EndpointConfiguration.Create(client.Configuration);
        configuration.OperationTimeout = (int)Wait.TotalMilliseconds;
        try
        {
            using DiscoveryClient discovery = await DiscoveryClient.CreateAsync(endpoint, configuration, client.Telemetry, ct: ct);
            ArrayOf<EndpointDescription> endpoints = await discovery.GetEndpointsAsync(default, ct);
            return endpoints.Count > 0
                ? new KnockAnswer(endpoint.Port, new Dictionary<string, IReadOnlyList<string>> { [OpcUaProtocol.Policy.Key] = OpcUaPolicies.Offered(endpoints) })
                : null;
        }
        catch (Exception ex) when (ex is ServiceResultException or ArgumentException)
        {
            // The system refuses some addresses, 0.0.0.0 or a host longer than
            // any name, as an argument rather than a connection: no server
            // answers there either. The library reports a cancelled request as
            // a fault of its own.
            ct.ThrowIfCancellationRequested();
            return null;
        }
    }
}
