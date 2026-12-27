using System.Text;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.AuditCopy;
using Xunit;

namespace DataRelay.WebStudio.Tests.AuditCopy;

public sealed class SyslogMessageTest
{
    private static readonly DateTimeOffset At = new(2026, 11, 4, 8, 30, 15, 250, TimeSpan.FromHours(1));

    // A message is its length in bytes, a space, and the RFC 5424 header in
    // UTC with facility "log audit" followed by the line untouched. Tried with
    // a line holding non-ASCII text, where counting characters instead of
    // bytes would cut the next message short at the server.
    [Fact]
    public void Framed_CountsBytes_AndKeepsTheLineUntouched()
    {
        byte[] framed = SyslogMessage.Framed(new AuditLogLine(42, "ab", At, "{\"é\":1}"), "PC-1");

        const string Message = "<110>1 2026-11-04T07:30:15.250000Z PC-1 DataRelay - 42 - {\"é\":1}";
        string expected = $"{Encoding.UTF8.GetByteCount(Message)} {Message}";
        Assert.Equal(expected, Encoding.UTF8.GetString(framed));
        Assert.DoesNotContain(framed.Take(4), each => each == 0xEF);
    }

    // A line whose time cannot be read still goes, with the format's mark for
    // a missing value: a line damaged here is exactly what the copy must show.
    [Fact]
    public void Framed_ALineWithNoTime_StillGoes()
    {
        string framed = Encoding.UTF8.GetString(SyslogMessage.Framed(new AuditLogLine(1, "ab", null, "x"), "PC"));

        Assert.EndsWith("<110>1 - PC DataRelay - 1 - x", framed, StringComparison.Ordinal);
    }

    // The header's host name allows only visible ASCII, up to 255 characters:
    // whatever a machine is called, the header keeps its seven fields. Tried
    // with spaces and an accent, with 300 letters, and with nothing usable.
    [Theory]
    [InlineData("Più Linea 3", "PiLinea3")]
    [InlineData("è è", "-")]
    public void Framed_TheHostName_KeepsToTheFormat(string machine, string expected)
    {
        string framed = Encoding.UTF8.GetString(SyslogMessage.Framed(new AuditLogLine(1, "ab", null, "x"), machine));

        Assert.Contains($" - {expected} DataRelay ", framed, StringComparison.Ordinal);
    }

    // A name over 255 characters would make a strict server refuse the message.
    [Fact]
    public void Framed_ALongHostName_IsCut()
    {
        string framed = Encoding.UTF8.GetString(SyslogMessage.Framed(new AuditLogLine(1, "ab", null, "x"), new string('a', 300)));

        Assert.Contains($" {new string('a', 255)} DataRelay ", framed, StringComparison.Ordinal);
    }
}
