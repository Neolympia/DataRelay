using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Logging;
using Opc.Ua;

namespace DataRelay.Protocols.OpcUa;

// The ids an OPC UA server hands out for the nodes of one session: a server
// finds a registered node without looking its name up at every request,
// which on an S7-1500 is most of what a read or a write of many tags costs.
// An id means nothing outside the session that asked for it, so one of these
// lives and ends with its session.
//
// Each node is asked about once. One the server did not register, whatever
// the reason, keeps its name, which every request accepts: a run never pays
// a second request that fails, and loses only speed. An S7-1500 past the
// maximum set in TIA Portal answers without an error and hands the names
// back as their ids, so those are counted too: the slowdown is said, never
// silent. This reads Siemens' server, which hands out ids of its own; a
// server that answers every name with itself would count all as slow.
[SuppressMessage(
    "Design",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "A run may still be taking its turn when the session closes, and a SemaphoreSlim whose wait handle is never asked for holds nothing to free.")]
internal sealed partial class RegisteredNodes(
    Func<string, NodeId> resolve,
    Func<ArrayOf<NodeId>, CancellationToken, Task<ArrayOf<NodeId>>> register,
    ILogger logger)
{
    private readonly ConcurrentDictionary<string, NodeId> _ids = new(StringComparer.Ordinal);

    // Runs of several transactions share the session and often the same
    // nodes: one at a time, so that none is registered twice and counted
    // twice against the server's maximum.
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);

    private int _byName;

    public bool TryGet(string address, out NodeId id) => _ids.TryGetValue(address, out id);

    // The nodes of this session addressed by name, the server having
    // registered no id for them.
    public int ByName => Volatile.Read(ref _byName);

    // After this, every address given has an id: the server's, or its own name.
    // True when some of them are left with their names.
    public async ValueTask<bool> RegisterAsync(IEnumerable<string> addresses, CancellationToken ct)
    {
        await _oneAtATime.WaitAsync(ct);
        try
        {
            List<string> missing = [.. addresses.Where(address => !_ids.ContainsKey(address)).Distinct(StringComparer.Ordinal)];
            if (missing.Count == 0)
            {
                return false;
            }

            ArrayOf<NodeId> names = missing.Select(resolve).ToArrayOf();
            long started = Stopwatch.GetTimestamp();
            ArrayOf<NodeId> ids;
            bool answered = true;
            try
            {
                ids = await register(names, ct);
                if (ids.Count != names.Count)
                {
                    throw new ServiceResultException(StatusCodes.BadUnexpectedError, $"{ids.Count} ids for {names.Count} nodes");
                }

                Log.Registered(logger, names.Count, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            }
            catch (ServiceResultException ex) when (ct.IsCancellationRequested)
            {
                // The nodes stay unknown and the next run asks for them
                // again, rather than leaving them by name for the session.
                // Whether the server registered them anyway, so that they
                // count twice against its maximum, is not yet confirmed.
                throw Interruption.Cancellation(ex, ct);
            }
            catch (ServiceResultException ex)
            {
                ids = names;
                answered = false;
                Log.NotRegistered(logger, names.Count, ServerText.Of(ex));
            }

            int byName = 0;
            for (int i = 0; i < missing.Count; i++)
            {
                _ids[missing[i]] = ids[i];
                if (ids[i] == names[i])
                {
                    byName++;
                }
            }

            if (byName == 0)
            {
                return false;
            }

            int total = Interlocked.Add(ref _byName, byName);
            if (answered)
            {
                Log.NamesHandedBack(logger, byName, names.Count, total);
            }

            return true;
        }
        finally
        {
            _oneAtATime.Release();
        }
    }

    private static partial class Log
    {
        [LoggerMessage(2104, LogLevel.Debug, "OPC UA: {Count} nodes registered in {Milliseconds} ms.")]
        public static partial void Registered(ILogger logger, int count, double milliseconds);

        [LoggerMessage(2105, LogLevel.Warning, "OPC UA: {Count} nodes could not be registered and stay addressed by name until the next connection, which is slower: {Detail}")]
        public static partial void NotRegistered(ILogger logger, int count, string detail);

        [LoggerMessage(2106, LogLevel.Warning, "OPC UA: the server registered no id for {Count} of {Asked} nodes, which stay addressed by name until the next connection and are slower; {Total} in this session. On an S7-1500 the maximum number of registered nodes is set in TIA Portal, in the OPC UA server settings of the CPU.")]
        public static partial void NamesHandedBack(ILogger logger, int count, int asked, int total);
    }
}
