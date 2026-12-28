using System.Collections.Concurrent;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Pieces;
using Opc.Ua;
using Opc.Ua.Client;

namespace DataRelay.Protocols.OpcUa;

// A session of its own for each look at a PLC, the browser's or the length
// probe's, opened as a station's is (the PLC's certificate has to be
// trusted) and closed once the answer is read. One is made for the whole
// client, since it holds the turns every look at a PLC takes.
internal sealed class BrowseCalls(OpcUaClient client)
{
    // The statuses of a server that has no node at the address asked for.
    internal static bool IsUnknownNode(StatusCode code) => code == StatusCodes.BadNodeIdUnknown || code == StatusCodes.BadNodeIdInvalid;

    // How long one look may take, session included, a level or all of a
    // length's probes alike: a level takes about 90 ms on the bench, but a
    // busy CPU checks certificates slowly; not yet measured on a controller
    // in service.
    public static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    // The sessions open for a look at one PLC, however many people, keys and
    // panels ask at once: a controller has a few, which its HMI and SCADA need
    // too. Whoever finds none free waits, within the time of their own look.
    public const int MostSessions = 2;

    // By the server's address: two stations may name the same PLC.
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _turns = new(StringComparer.OrdinalIgnoreCase);

    public static bool TryParse(IOpcUaDialect dialect, string address, out ExpandedNodeId parsed)
    {
        try
        {
            // A node the server lists outside a station's form comes back in full.
            parsed = dialect.NodeOfText(address) ?? ExpandedNodeId.Parse(address);
            return true;
        }
        catch (Exception ex) when (ex is ServiceResultException or ArgumentException)
        {
            parsed = ExpandedNodeId.Null;
            return false;
        }
    }

    // The host and the port alone: a port left out, or a user's name before
    // the host, would make another PLC of the same one.
    internal static string PlcOf(Uri endpoint) => $"{endpoint.DnsSafeHost}:{OpcUaAddress.PortOf(endpoint)}";

    // Only opening the session throws TransactionException; what is read in
    // it fails as the OPC UA stack does.
    public async Task<PlcBrowse> InSessionAsync(
        PlcLink plc, ExpandedNodeId? wanted, Func<ISession, NodeId?, CancellationToken, Task<PlcBrowse>> read, CancellationToken ct)
    {
        SemaphoreSlim turns = _turns.GetOrAdd(PlcOf(OpcUaClient.Over(plc).Endpoint), _ => new SemaphoreSlim(MostSessions));
        await turns.WaitAsync(ct);
        try
        {
            await using BrowseSession browse = await client.OpenBrowseAsync(plc, ct);
            return await ReadAsync(browse, plc, wanted, read, ct);
        }
        catch (TransactionException ex)
        {
            return new PlcUnreachable(ex.Error.Detail);
        }
        finally
        {
            turns.Release();
        }
    }

    private static async Task<PlcBrowse> ReadAsync(
        BrowseSession browse, PlcLink plc, ExpandedNodeId? wanted, Func<ISession, NodeId?, CancellationToken, Task<PlcBrowse>> read, CancellationToken ct)
    {
        using var reading = CancellationTokenSource.CreateLinkedTokenSource(ct, browse.Withdrawn);
        try
        {
            NodeId? node = wanted is { } named ? ExpandedNodeId.ToNodeId(named, browse.Session.NamespaceUris) : null;
            if (node is { IsNull: true })
            {
                return new PlcNodeUnknown();
            }

            return await read(browse.Session, node, reading.Token);
        }
        catch (ServiceResultException ex) when (ct.IsCancellationRequested)
        {
            throw Interruption.Cancellation(ex, ct);
        }
        catch (Exception ex) when ((ex is OperationCanceledException or ServiceResultException) && browse.Withdrawn.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            return new PlcUnreachable($"{OpcUaClient.Over(plc).Endpoint}: the PLC's certificate is no longer trusted.");
        }
        catch (ServiceResultException ex) when (IsUnknownNode(ex.StatusCode))
        {
            return new PlcNodeUnknown();
        }
        catch (ServiceResultException ex)
        {
            return new PlcUnreachable($"{OpcUaClient.Over(plc).Endpoint}: {ServerText.Of(ex)}");
        }
    }
}
