using System.Globalization;
using System.Text;
using DataRelay.WebStudio.Audit;

namespace DataRelay.WebStudio.AuditCopy;

// A line of the log as a syslog message (RFC 5424), preceded by its length in
// bytes as syslog over TLS asks (RFC 5425). The line goes as the message's
// text exactly as it stands in the file, with no byte-order mark, so the copy
// can be compared with the original and its hashes checked. The message id is
// the entry's sequence number, for a server's filters and for telling a
// repeated entry.
public static class SyslogMessage
{
    // Facility 13, "log audit", severity 6, "informational": 13 * 8 + 6.
    private const int Priority = 110;
    private const string Nil = "-";

    public static byte[] Framed(AuditLogLine line, string machine)
    {
        ArgumentNullException.ThrowIfNull(line);

        string time = line.Time?.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", CultureInfo.InvariantCulture) ?? Nil;
        string message = $"<{Priority}>1 {time} {HostName(machine)} DataRelay {Nil} {line.Sequence.ToString(CultureInfo.InvariantCulture)} {Nil} {line.Text}";
        byte[] bytes = Encoding.UTF8.GetBytes(message);
        return [.. Encoding.ASCII.GetBytes(bytes.Length.ToString(CultureInfo.InvariantCulture) + " "), .. bytes];
    }

    // The format allows only visible ASCII here, up to 255 characters, and a
    // machine's name need not keep to that.
    private static string HostName(string machine)
    {
        string name = new([.. machine.Where(each => each is > ' ' and <= '~').Take(255)]);
        return name.Length == 0 ? Nil : name;
    }
}
