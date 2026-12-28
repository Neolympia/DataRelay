using System.Text;
using DataRelay.WebStudio.AuditCopy;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.KeyCopy;
using DataRelay.WebStudio.Snapshot;

namespace DataRelay.WebStudio.Commands;

// A kind of file a command sends: Name begins a refusal ("The snapshot"),
// Description says what a file should have been, Largest is the largest its
// route takes, and IsOne tells from the content whether it is of the kind.
public sealed record InputKind(string Name, string Description, long Largest, Func<byte[], bool> IsOne)
{
    public static InputKind Snapshot { get; } =
        new("The snapshot", "a snapshot of DataRelay", LargestFor(SnapshotEndpoints.MaxBodyBytes), content => Begins(content, SnapshotFile.SealedHeader) || Begins(content, SnapshotFile.PasswordHeader));

    public static InputKind KeyCopy { get; } =
        new("The key copy", "a key copy of DataRelay", LargestFor(KeyCopyEndpoints.MaxBodyBytes), content => Begins(content, KeyCopyFile.Header));

    // The route takes it as text beside the host and the port. A file that
    // holds the certificate's private key as well is not sent.
    public static InputKind Certificates { get; } =
        new("The certificate file", "a PEM file that holds certificates and no private key", AuditCopyEndpoints.MaxBodyBytes / 2, HoldsCertificatesAlone);

    // The file goes in base64, four characters for every three bytes.
    private static long LargestFor(long maxBodyBytes) => maxBodyBytes / 4 * 3;

    private static bool Begins(byte[] content, string header) => content.AsSpan().StartsWith(Encoding.ASCII.GetBytes(header));

    private static bool HoldsCertificatesAlone(byte[] content)
    {
        string text = Encoding.UTF8.GetString(content);
        return text.Contains("-----BEGIN CERTIFICATE-----", StringComparison.Ordinal) && !PemText.HoldsPrivateKey(text);
    }
}
