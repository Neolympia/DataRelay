using System.CommandLine;
using System.Globalization;
using System.Text;
using System.Text.Json;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Commands;

// DataRelay certificates: the PLCs' certificates as the Certificates page
// lists them, to check against each PLC's panel and trust, distrust or
// discard, and DataRelay's own, to give to the PLCs.
public static class CertificatesCommand
{
    private const string Path = "/api/certificates";
    private const string OwnPath = "/api/certificates/own";

    public static RouteCommand Make(CommandKit kit)
    {
        ArgumentNullException.ThrowIfNull(kit);
        return new RouteCommand("certificates", "List the PLCs' certificates and DataRelay's own, and trust, distrust or discard a PLC's.")
        {
            kit.Reads("list", "List the PLCs' certificates, each with both fingerprints and the stations that presented it.", Path, answer => string.Concat(answer.EnumerateArray().Select(Plc))),
            kit.Reads("own", "List DataRelay's own certificates: the ones its PLCs trust and the one browsers see.", OwnPath, answer => string.Concat(answer.EnumerateArray().Select(Own))),
            Change(kit, "trust", "Trust a PLC's certificate, once checked against the PLC's own panel.", "/api/certificates/{thumbprint}/trust", "is trusted"),
            Change(kit, "distrust", "Stop trusting a PLC's certificate: its PLC is refused from then on.", "/api/certificates/{thumbprint}/distrust", "is no longer trusted"),
            Change(kit, "discard", "Discard a PLC's certificate that is not trusted, so the list no longer shows it.", "/api/certificates/{thumbprint}/discard", "is discarded")
        };
    }

    private static string Plc(JsonElement certificate)
    {
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"{certificate.GetProperty("thumbprint").GetString()}  {certificate.GetProperty("standing").GetString()}  {certificate.GetProperty("subject").GetString()}");
        text.AppendLine(CultureInfo.InvariantCulture, $"  SHA-256 {certificate.GetProperty("sha256").GetString()}");
        text.AppendLine(CultureInfo.InvariantCulture, $"  issued by {certificate.GetProperty("issuer").GetString()}, valid {Day(certificate, "notBefore")} to {Day(certificate, "notAfter")}");
        string stations = string.Join(", ", certificate.GetProperty("stations").EnumerateArray().Select(station => station.GetString()));
        if (stations.Length > 0)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"  presented by {stations}");
        }

        if (certificate.GetProperty("revocationListMissing").GetBoolean())
        {
            text.AppendLine("  refused even once trusted: an authority of its chain has no revocation list here");
        }

        return text.ToString();
    }

    // The protocol's label is the key of a text of the page, which the
    // terminal has not: a certificate the PLCs trust is told by its key type.
    private static string Own(JsonElement certificate)
    {
        string use = certificate.GetProperty("protocol").ValueKind == JsonValueKind.String
            ? $"PLCs, {certificate.GetProperty("keyType").GetString()}"
            : "HTTPS";
        string expired = certificate.GetProperty("expired").GetBoolean() ? "  expired" : "";
        return $"{use}  {certificate.GetProperty("subject").GetString()}  valid to {Day(certificate, "notAfter")}{expired}{Environment.NewLine}  SHA-256 {certificate.GetProperty("sha256").GetString()}{Environment.NewLine}";
    }

    private static RouteCommand Change(CommandKit kit, string name, string description, string route, string outcome)
    {
        var thumbprint = new Argument<string>("thumbprint") { Description = "The certificate's thumbprint, as DataRelay certificates list shows it." };
        var reason = new Option<string>("--reason") { Description = "Why, for the audit log." };
        RouteCommand command = kit.Answers(kit.SignsIn(new RouteCommand(name, description, $"POST {route}") { thumbprint, reason }));
        kit.Runs(command, async (parsed, cancel) =>
        {
            await using StudioClient client = await kit.SignedInAsync(parsed, cancel);
            string named = parsed.GetValue(thumbprint)!;
            await client.PostAsync(StudioClient.PathOf(route, named), new ChangeReason(parsed.GetValue(reason)), cancel);
            await kit.SayAsync(parsed, $"The certificate {named} {outcome}.");
        });
        return command;
    }

    private static string Day(JsonElement certificate, string property) =>
        certificate.GetProperty(property).GetDateTimeOffset().ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
