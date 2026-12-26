namespace DataRelay.WebStudio.Common;

// A name somebody chose (a station's, a transaction's, a procedure's) set in
// a text of ours: between quotes, with its own quotes and backslashes marked,
// so nothing written in it can be read as what follows it. The page reads
// the same marks (fieldPath.ts).
internal static class GivenName
{
    public static string Quoted(string name) =>
        $"\"{name.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)}\"";
}
