using System.Net;

namespace DataRelay.WebStudio.Hosting;

// The reverse proxies whose word DataRelay takes for where a request came
// from. A proxy passes the browser's address in X-Forwarded-For, but anyone
// can write that header: believed from anywhere, it would let a password
// guesser invent a new address for every attempt. So it is believed only
// from the addresses listed here, and ignored from everywhere else - which
// is also what happens when nothing is listed.
public sealed record TrustedProxies(IReadOnlyList<IPNetwork> Networks)
{
    public const string Variable = "DATARELAY_TRUSTED_PROXIES";

    public static TrustedProxies None { get; } = new([]);

    public bool Any => Networks.Count > 0;

    internal static TrustedProxies? FromEnvironment(out string? error) =>
        Parse(Environment.GetEnvironmentVariable(Variable), out error);

    // Addresses or networks, separated by commas, semicolons, spaces or tabs:
    // "127.0.0.1, 10.0.5.0/24, ::1". A wrong entry is an error rather than
    // something to skip: a security setting half understood is worse than
    // one refused.
    public static TrustedProxies? Parse(string? text, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return None;
        }

        List<IPNetwork> networks = [];
        foreach (string entry in text.Split([',', ';', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (IPNetwork.TryParse(entry, out IPNetwork network))
            {
                networks.Add(network);
            }
            else if (IPAddress.TryParse(entry, out IPAddress? address))
            {
                networks.Add(new IPNetwork(address, address.GetAddressBytes().Length * 8));
            }
            else
            {
                error = $"{Variable}: '{entry}' is neither an address nor a network such as 10.0.5.0/24.";
                return null;
            }
        }

        return new TrustedProxies(networks);
    }
}
