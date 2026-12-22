using System.Diagnostics.CodeAnalysis;
using System.Net;

namespace DataRelay.Engine.Search;

// Addresses a person asked to search, beyond this computer's networks: one
// made by TryRead cannot be invalid.
public sealed record SearchRange
{
    // A search asks slowly, so a longer range would keep a person waiting
    // for minutes; and a typing error cannot sweep a whole plant.
    public const int MostAddresses = 1024;

    private SearchRange(IPAddress first, IPAddress last) => (First, Last) = (first, last);

    public IPAddress First { get; }

    public IPAddress Last { get; }

    public static bool TryRead(string? first, string? last, [NotNullWhen(true)] out SearchRange? range, out SearchRangeFault fault)
    {
        range = null;
        if (Device(first) is not { } from || Device(last) is not { } to)
        {
            fault = SearchRangeFault.NotADevicesAddress;
            return false;
        }

        uint start = Ipv4.Number(from);
        uint end = Ipv4.Number(to);
        if (end < start)
        {
            fault = SearchRangeFault.Backwards;
            return false;
        }

        if (end - start >= MostAddresses)
        {
            fault = SearchRangeFault.TooLong;
            return false;
        }

        fault = SearchRangeFault.None;
        range = new SearchRange(from, to);
        return true;
    }

    internal bool Contains(IPAddress address) =>
        Ipv4.Is(address) && Ipv4.Number(address) is var number && number >= Ipv4.Number(First) && number <= Ipv4.Number(Last);

    internal IEnumerable<IPAddress> Addresses()
    {
        uint first = Ipv4.Number(First);
        uint count = Ipv4.Number(Last) - first + 1;
        for (uint at = 0; at < count; at++)
        {
            yield return Ipv4.Address(first + at);
        }
    }

    // Written in full, since a shorter spelling reads as another address
    // than the person meant; and never one no device on a network has.
    private static IPAddress? Device(string? text) =>
        IPAddress.TryParse(text, out IPAddress? address) && Ipv4.Is(address) && address.ToString() == text
            && address.GetAddressBytes() is [> 0 and < 224 and not 127, ..]
            ? address
            : null;
}
