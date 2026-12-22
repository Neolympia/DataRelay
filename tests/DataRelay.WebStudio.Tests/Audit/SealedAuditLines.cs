using System.Text;
using DataRelay.Engine.Secrets;

namespace DataRelay.WebStudio.Tests.Audit;

// An audit file's lines as someone holding the data key sees them: opened to
// the plain JSON line, and written back sealed for that file's month.
internal static class SealedAuditLines
{
    public static string[] Open(DataSeal seal, string file) =>
        [.. File.ReadAllLines(file).Select(line => Encoding.UTF8.GetString(
            seal.Unseal(Convert.FromBase64String(line), PurposeOf(file))
            ?? throw new InvalidOperationException("The line does not open.")))];

    public static void Write(DataSeal seal, string file, IEnumerable<string> plainLines) =>
        File.WriteAllLines(file, plainLines.Select(line =>
            Convert.ToBase64String(seal.Seal(Encoding.UTF8.GetBytes(line), PurposeOf(file)))));

    private static string PurposeOf(string file) =>
        $"DataRelay audit {Path.GetFileNameWithoutExtension(file).ToUpperInvariant()}";
}
