using System.Globalization;
using System.Net;

namespace DataRelay.WebStudio.Hosting;

// Where the studio answers on this machine. Plain HTTP, and on loopback only:
// traffic that never leaves the machine has nobody in between to read it,
// and whoever works at the machine itself sees no certificate warning. Only
// the port can change, for a machine where another program already holds
// the default one.
public sealed record LocalListening(int Port)
{
    public const string Variable = "DATARELAY_PORT";
    public const int DefaultPort = 5100;

    public static LocalListening Default { get; } = new(DefaultPort);

    public string Url => $"http://localhost:{Port.ToString(CultureInfo.InvariantCulture)}";

    internal static LocalListening? FromEnvironment(out string? error) =>
        Parse(Environment.GetEnvironmentVariable(Variable), out error);

    // A port number alone: an address here would let the variable open the
    // studio's plain HTTP to the network, which only DATARELAY_LISTEN does,
    // and over HTTPS. A value that cannot be understood stops the start.
    public static LocalListening? Parse(string? text, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return Default;
        }

        if (!int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int port)
            || port is < 1 or > IPEndPoint.MaxPort)
        {
            error = $"{Variable}: '{text}' is not a port, such as {DefaultPort}.";
            return null;
        }

        return new LocalListening(port);
    }
}
