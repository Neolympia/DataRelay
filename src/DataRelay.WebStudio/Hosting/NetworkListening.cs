using System.Net;

namespace DataRelay.WebStudio.Hosting;

// Where DataRelay listens for other computers, if anywhere. Nothing is
// opened to the network unless somebody asks, and what is opened speaks
// only HTTPS: the studio carries passwords and session cookies, and on a
// plant network anything in between could read them.
public sealed record NetworkListening(IPEndPoint EndPoint)
{
    public const string Variable = "DATARELAY_LISTEN";
    public const int DefaultPort = 5443;

    // Every interface, IPv4 and IPv6 alike.
    public bool OnEveryInterface => EndPoint.Address.Equals(IPAddress.IPv6Any);

    // Null with no error when nobody asked for the network.
    internal static NetworkListening? FromEnvironment(LocalListening local, out string? error) =>
        Parse(Environment.GetEnvironmentVariable(Variable), local, out error);

    // "5443" or "*:5443" for every interface, "10.0.5.12:5443" for one,
    // "10.0.5.12" for one on the default port. Like the proxies, a value that
    // cannot be understood stops the start rather than being guessed at.
    public static NetworkListening? Parse(string? text, LocalListening local, out string? error)
    {
        ArgumentNullException.ThrowIfNull(local);
        error = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        string value = text.Trim();
        if (value.StartsWith("*:", StringComparison.Ordinal))
        {
            value = value[2..];
        }

        IPEndPoint? endPoint = int.TryParse(value, out int port)
            ? new IPEndPoint(IPAddress.IPv6Any, port)
            : IPEndPoint.TryParse(value, out IPEndPoint? parsed)
                ? new IPEndPoint(parsed.Address, parsed.Port == 0 ? DefaultPort : parsed.Port)
                : null;

        if (endPoint is null || endPoint.Port is < 1 or > IPEndPoint.MaxPort)
        {
            error = $"{Variable}: '{text}' is not a port or an address with a port, such as 5443 or 10.0.5.12:5443.";
            return null;
        }

        if (endPoint.Port == local.Port)
        {
            error = $"{Variable}: port {endPoint.Port} is where the studio already answers on this machine; pick another, such as {DefaultPort}.";
            return null;
        }

        return new NetworkListening(endPoint);
    }
}
