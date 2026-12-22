using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Dispatch;

// The PLC certificates of every protocol that keeps some, as one list. A
// thumbprint names one certificate wherever it is kept, so a change goes to
// the first protocol that holds it.
public sealed class ProtocolCertificates(PlcProtocols protocols) : IPlcCertificates
{
    private IEnumerable<IPlcCertificates> Stores =>
        protocols.All.Select(protocol => protocol.Certificates).OfType<IPlcCertificates>();

    public async Task<IReadOnlyList<PlcCertificate>> ListAsync(CancellationToken ct)
    {
        List<PlcCertificate> all = [];
        foreach (IPlcCertificates store in Stores)
        {
            all.AddRange(await store.ListAsync(ct));
        }

        return all;
    }

    public Task<bool> TrustAsync(string thumbprint, CancellationToken ct) => FirstAsync(store => store.TrustAsync(thumbprint, ct));

    public Task<bool> DistrustAsync(string thumbprint, CancellationToken ct) => FirstAsync(store => store.DistrustAsync(thumbprint, ct));

    public Task<bool> DiscardAsync(string thumbprint, CancellationToken ct) => FirstAsync(store => store.DiscardAsync(thumbprint, ct));

    private async Task<bool> FirstAsync(Func<IPlcCertificates, Task<bool>> change)
    {
        foreach (IPlcCertificates store in Stores)
        {
            if (await change(store))
            {
                return true;
            }
        }

        return false;
    }
}
