using System.Globalization;

namespace DataRelay.Protocols.OpcUa;

// A PLC's address as people type it, made an endpoint: a bare address, with
// or without a port and a path, is given the one transport the engine speaks
// and, without a port, OPC UA's registered one, 4840, placed before the path.
// An IPv6 address carries a port only inside brackets, so one typed bare is
// all address. Anything else is left for validation to name.
internal static class OpcUaAddress
{
    // Where OPC UA servers listen when an address names no port.
    private const int RegisteredPort = 4840;

    private static readonly string DefaultPort = RegisteredPort.ToString(CultureInfo.InvariantCulture);

    public static string Completed(string typed)
    {
        ArgumentNullException.ThrowIfNull(typed);

        string text = typed.Trim();
        if (text.Length == 0 || HasScheme(text))
        {
            return text;
        }

        string asTyped = $"{OpcUaProtocol.Scheme}://{text}";

        // A bare IPv6 address is bracketed whole, a prefix length with it,
        // which the URL leaves out, rather than taken for a path.
        if (!text.StartsWith('[') && text.Count(each => each == ':') > 1)
        {
            return Endpoint($"[{text}]", DefaultPort, "");
        }

        int slash = text.IndexOf('/', StringComparison.Ordinal);
        string authority = slash < 0 ? text : text[..slash];
        string path = slash < 0 ? "" : text[slash..];

        int hostEnd = authority.StartsWith('[') ? authority.IndexOf(']', StringComparison.Ordinal) + 1 : authority.LastIndexOf(':');
        if (hostEnd < 0 || hostEnd == authority.Length)
        {
            return Endpoint(authority, DefaultPort, path);
        }

        // Brackets never closed, or a colon with no host before it.
        if (hostEnd == 0)
        {
            return asTyped;
        }

        string host = authority[..hostEnd];
        string rest = authority[hostEnd..];

        // A colon left without a port asks for the default; a port that is
        // not a number, or text after the brackets, stays as typed.
        return rest.StartsWith(':') && rest[1..].All(char.IsAsciiDigit)
            ? Endpoint(host, rest.Length == 1 ? DefaultPort : rest[1..], path)
            : asTyped;
    }

    private static string Endpoint(string host, string port, string path) => $"{OpcUaProtocol.Scheme}://{host}:{port}{path}";

    public static int PortOf(Uri endpoint) => endpoint.Port > 0 ? endpoint.Port : RegisteredPort;

    // Written in full, whatever its transport: validation names a wrong one.
    private static bool HasScheme(string text)
    {
        int end = text.IndexOf("://", StringComparison.Ordinal);
        return end > 0 && text[..end].All(each => char.IsAsciiLetter(each) || each == '.');
    }
}
