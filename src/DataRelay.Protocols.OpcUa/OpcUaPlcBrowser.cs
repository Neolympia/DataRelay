using System.Net.Sockets;
using DataRelay.Engine.Pieces;
using Opc.Ua;

namespace DataRelay.Protocols.OpcUa;

// Browses a PLC for the editor, a level in a session of its own; the
// dialect of its controller reads the level. A node never gives more
// children than the browse asks for.
internal sealed class OpcUaPlcBrowser(OpcUaClient client, OpcUaDialects dialects) : IPlcBrowser
{
    private readonly BrowseCalls _calls = new(client);

    // On a plant network an endpoint takes a TCP connection in milliseconds.
    public TimeSpan ReachWait { get; } = TimeSpan.FromSeconds(2);

    public TimeSpan BrowseWait => BrowseCalls.Wait;

    public async Task<bool> IsReachableAsync(PlcLink plc, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plc);

        Uri endpoint = OpcUaClient.Over(plc).Endpoint;
        using var connection = new TcpClient();
        try
        {
            // DnsSafeHost, since Host keeps the brackets of an IPv6 address.
            await connection.ConnectAsync(endpoint.DnsSafeHost, endpoint.Port > 0 ? endpoint.Port : OpcUaAddress.RegisteredPort, ct);
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    public Task<PlcBrowse> ChildrenAsync(PlcLink plc, string? address, int limit, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plc);

        IOpcUaDialect dialect = dialects.For(plc.Controller);
        ExpandedNodeId? wanted = null;
        if (address is not null)
        {
            if (!BrowseCalls.TryParse(dialect, address, out ExpandedNodeId parsed))
            {
                return Task.FromResult<PlcBrowse>(new PlcNodeUnknown());
            }

            wanted = parsed;
        }

        return _calls.InSessionAsync(plc, wanted, (session, node, token) => dialect.ChildrenAsync(session, node, limit, token), ct);
    }
}
