namespace DataRelay.Probes.Snmp;

// Reads whole columns of an agent's tables with GetNext, several columns of
// one table in each request, so a table costs one request per row instead
// of one per cell. A column ends where the agent leaves it, says it has
// nothing after it, goes backwards or reaches MostRows; the walk ends when
// every column has, when the agent stops answering, or when time is up, and
// gives back what it read so far.
internal static class ColumnWalk
{
    // A PLC's tables have a row per port or neighbour, a switch's a few
    // dozen; past this a table is no device of a plant's cell, and reading
    // on would only cost the network and memory.
    public const int MostRows = 256;

    // Exceptions of version 2 in place of a value (noSuchObject,
    // noSuchInstance, endOfMibView): an agent that mixes the versions ends a
    // column with one.
    private const byte FirstException = 0x80;

    public static async Task<SnmpTable> WalkAsync(SnmpSession session, IReadOnlyList<Oid> columns, CancellationToken timeUp, CancellationToken ct)
    {
        var table = new SnmpTable();
        List<Oid> open = [.. columns];
        Dictionary<Oid, Oid> last = columns.ToDictionary(column => column, column => column);
        while (open.Count > 0 && !timeUp.IsCancellationRequested)
        {
            SnmpResponse? answer = await session.AskAsync(BerTag.GetNextRequest, [.. open.Select(column => last[column])], ct);
            if (answer is null)
            {
                break;
            }

            if (answer.ErrorStatus == SnmpResponse.NoSuchName && answer.ErrorIndex >= 1 && answer.ErrorIndex <= open.Count)
            {
                // Version 1 answers no value at all when one column has
                // nothing after it: that column is done, the others are
                // asked again.
                open.RemoveAt(answer.ErrorIndex - 1);
                continue;
            }

            if (answer.ErrorStatus == SnmpResponse.TooBig && open.Count > 1)
            {
                foreach (Oid column in open)
                {
                    table.AddAll(await WalkAsync(session, [column], timeUp, ct));
                }

                break;
            }

            if (answer.ErrorStatus != SnmpResponse.NoError || answer.Bindings.Count != open.Count)
            {
                break;
            }

            for (int i = open.Count - 1; i >= 0; i--)
            {
                Oid column = open[i];
                SnmpBinding binding = answer.Bindings[i];
                if (!binding.Oid.IsUnder(column) || binding.Oid.CompareTo(last[column]) <= 0 || binding.Tag >= FirstException)
                {
                    open.RemoveAt(i);
                    continue;
                }

                table.Add(column, binding);
                last[column] = binding.Oid;
                if (table.Count(column) >= MostRows)
                {
                    open.RemoveAt(i);
                }
            }
        }

        return table;
    }
}
