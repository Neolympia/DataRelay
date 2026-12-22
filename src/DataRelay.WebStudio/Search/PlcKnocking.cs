using DataRelay.Engine.Dispatch;
using DataRelay.Engine.Pieces;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Search;

// What answers at an address a person typed for a new station, through the
// protocol the station would use: the knock the search makes where a probe
// recognised a device, so a PLC entered by hand is offered the same choices
// as one found. The audit log does not hold it: it reads only what the
// server tells any client before a session, as every station does when it
// connects.
public sealed class PlcKnocking(PieceCatalog catalog, PlcProtocols protocols)
{
    public async Task<Reply> KnockAsync(string? protocol, string? address, CancellationToken ct)
    {
        if (catalog.Protocols.FirstOrDefault(each => each.Name == protocol) is not { } known)
        {
            return Reply.No(
                new Refusal("search.protocolUnknown", $"No protocol is called '{protocol}'.", new Dictionary<string, object> { ["protocol"] = protocol ?? string.Empty }),
                StatusCodes.Status400BadRequest);
        }

        if (string.IsNullOrWhiteSpace(address))
        {
            return Reply.No(new Refusal("search.addressMissing", "Give the address to ask."), StatusCodes.Status400BadRequest);
        }

        // A protocol that cannot knock tells nothing of what its servers offer.
        KnockAnswer? answer = protocols.Of(known)?.Knock is { } knock ? await WithinWaitAsync(knock, address.Trim(), ct) : null;
        return Reply.Ok(new { answer = answer is null ? null : PlcSearch.Answered(known.Name, address.Trim(), answer) });
    }

    // A server silent past the knock's wait did not answer.
    private static async Task<KnockAnswer?> WithinWaitAsync(IPlcKnock knock, string address, CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(knock.Wait);
        try
        {
            return await knock.KnockAsync(address, linked.Token).WaitAsync(linked.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }
}
