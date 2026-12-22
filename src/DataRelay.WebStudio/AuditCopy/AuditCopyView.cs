namespace DataRelay.WebStudio.AuditCopy;

// Where the log is copied to, and how that is going, as its route and its MCP
// tool both show it.
public sealed record AuditCopyView(string? Host, int? Port, string? TrustedCertificates, IReadOnlyList<string> Fingerprints, AuditCopyStatus Status)
{
    public static AuditCopyView Of(AuditCopySettings settings, AuditCopier copier)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(copier);
        AuditCopyTarget? target = settings.Current;
        return new AuditCopyView(target?.Host, target?.Port, target?.TrustedCertificates, target?.Fingerprints() ?? [], copier.Status);
    }
}
