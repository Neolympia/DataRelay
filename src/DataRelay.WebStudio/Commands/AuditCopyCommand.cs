using System.CommandLine;
using System.Globalization;
using System.Text;
using System.Text.Json;
using DataRelay.WebStudio.AuditCopy;

namespace DataRelay.WebStudio.Commands;

// DataRelay audit-copy: where the audit log is copied to over syslog with
// TLS, and how that is going, as the page's Audit copy shows it; set or
// stopped as there.
public static class AuditCopyCommand
{
    private const string Path = "/api/audit-copy";

    // The largest certificate file the route takes, its body holding it as
    // text beside the host and the port.
    private const long LargestCertificates = AuditCopyEndpoints.MaxBodyBytes / 2;

    public static RouteCommand Make(CommandKit kit)
    {
        ArgumentNullException.ThrowIfNull(kit);
        return new RouteCommand("audit-copy", "Show where the audit log is copied to and how that goes, set the syslog server, or stop the copy.")
        {
            kit.Reads("show", "Show the syslog server the audit log is copied to, the certificates trusted for it and how far the copy has come.", Path, View),
            Set(kit), Stop(kit)
        };
    }

    private static RouteCommand Set(CommandKit kit)
    {
        var host = new Argument<string>("host") { Description = "The syslog server's name or address." };
        var port = new Option<int>("--port") { Description = $"Its port for syslog over TLS; {AuditCopyTarget.UsualPort} when not given.", DefaultValueFactory = _ => AuditCopyTarget.UsualPort };
        var trust = new Option<FileInfo>("--trust") { Description = "A PEM file with the authority that signed the server's certificate, or that certificate when self-signed, trusted instead of the computer's authorities; without it, the computer's are." };
        RouteCommand command = kit.Answers(kit.SignsIn(new RouteCommand(
            "set",
            "Copy the audit log to a syslog server over TLS from now on, from its first entry the server lacks.",
            $"PUT {Path}") { host, port, trust }));
        kit.Runs(command, async (parsed, cancel) =>
        {
            string? certificates = parsed.GetValue(trust) is { } file
                ? Encoding.UTF8.GetString(await InputFile.ReadAsync(file.FullName, "The certificate file", LargestCertificates, cancel))
                : null;
            await using StudioClient client = await kit.SignedInAsync(parsed, cancel);
            var body = new AuditCopyEndpoints.TargetRequest { Host = parsed.GetValue(host), Port = parsed.GetValue(port), TrustedCertificates = certificates };
            await kit.WriteAsync(parsed, await client.PutAsync(Path, body, cancel), View);
        });
        return command;
    }

    private static RouteCommand Stop(CommandKit kit)
    {
        RouteCommand command = kit.Answers(kit.SignsIn(new RouteCommand("stop", "Stop copying the audit log.", $"DELETE {Path}")));
        kit.Runs(command, async (parsed, cancel) =>
        {
            await using StudioClient client = await kit.SignedInAsync(parsed, cancel);
            await client.DeleteAsync(Path, cancel);
            await kit.SayAsync(parsed, "The audit log is no longer copied.");
        });
        return command;
    }

    private static string View(JsonElement view)
    {
        var text = new StringBuilder();
        if (view.GetProperty("host").ValueKind != JsonValueKind.String)
        {
            text.AppendLine("The audit log is not copied anywhere.");
            return text.ToString();
        }

        string[] fingerprints = [.. view.GetProperty("fingerprints").EnumerateArray().Select(each => each.GetString()!)];
        text.AppendLine(CultureInfo.InvariantCulture, $"Copied to {view.GetProperty("host").GetString()}:{view.GetProperty("port").GetInt32()}, trusting {(fingerprints.Length == 0 ? "the computer's authorities" : "these certificates alone")}");
        foreach (string fingerprint in fingerprints)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"  SHA-256 {fingerprint}");
        }

        JsonElement status = view.GetProperty("status");
        text.AppendLine(CultureInfo.InvariantCulture, $"{State(status)}; the server has entries through #{status.GetProperty("copiedThrough").GetInt64()}.");
        return text.ToString();
    }

    private static string State(JsonElement status)
    {
        string since = status.GetProperty("since") is { ValueKind: JsonValueKind.String } moment
            ? " since " + moment.GetDateTimeOffset().ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)
            : string.Empty;
        return status.GetProperty("state").GetString() switch
        {
            // Off with a server set: the copy has not begun yet.
            nameof(AuditCopyState.Off) => "Starting",
            nameof(AuditCopyState.Connecting) => "Connecting",
            nameof(AuditCopyState.Copying) => "Copying",
            _ => CommandKit.TextOf(status, "problem", string.Empty) switch
            {
                nameof(AuditCopyProblem.Unreachable) => $"Lost{since}: the server does not answer",
                nameof(AuditCopyProblem.Certificate) => $"Lost{since}: the server's certificate is not trusted, or names another host",
                nameof(AuditCopyProblem.Settings) => $"Lost{since}: the copy's settings cannot be read",
                nameof(AuditCopyProblem.Local) => $"Lost{since}: the audit log cannot be read here",
                _ => $"Lost{since}"
            }
        };
    }
}
