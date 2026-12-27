using System.Globalization;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Snapshot;

// What a snapshot holds, for whoever is about to restore it: names and
// counts, never a value. ProtocolFiles counts what the protocols keep of
// their own, such as their keys and the certificates they trust.
public sealed record SnapshotSummary(
    DateTimeOffset MadeAt,
    string Computer,
    IReadOnlyList<string> Stations,
    IReadOnlyList<string> Credentials,
    int Accounts,
    bool CopiesAuditLog,
    bool FourEyes,
    bool HttpsCertificate,
    int ProtocolFiles)
{
    // The same, for the audit log.
    public string Detail() => string.Create(
        CultureInfo.InvariantCulture,
        $"{Stations.Count} station(s){Named(Stations)}, {Credentials.Count} credential(s){Named(Credentials)}, {Accounts} account(s), audit log copied elsewhere: {Yes(CopiesAuditLog)}, four eyes on: {Yes(FourEyes)}, own HTTPS certificate: {Yes(HttpsCertificate)}, {ProtocolFiles} protocol file(s), made {MadeAt:u} on {Computer}");

    private static string Named(IReadOnlyList<string> names) =>
        names.Count == 0 ? string.Empty : $" ({string.Join(", ", names.Select(GivenName.Quoted))})";

    private static string Yes(bool value) => value ? "yes" : "no";
}
