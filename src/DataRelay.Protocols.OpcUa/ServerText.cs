using DataRelay.Engine.Diagnostics;

namespace DataRelay.Protocols.OpcUa;

// What the OPC UA stack says went wrong, for an error, a status or a log line.
// The server's own words are in it, and whatever answers at a PLC's address
// chooses how many there are: a station that tries again every few seconds
// would write them all each time.
internal static class ServerText
{
    private const int Longest = 500;

    public static string Of(Exception ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        return Of(ex.Message);
    }

    public static string Of(string text) => ForeignText.Abridged(text, Longest);
}
