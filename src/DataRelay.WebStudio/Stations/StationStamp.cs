using System.Security.Cryptography;
using System.Text;

namespace DataRelay.WebStudio.Stations;

// Which text a station's file holds, so a save can say which one it was made
// from: the same text always has the same stamp, whoever wrote it and
// whenever.
internal static class StationStamp
{
    public static string Of(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
