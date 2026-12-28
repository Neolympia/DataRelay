namespace DataRelay.WebStudio.Common;

// What PEM text holds, read from its headers alone: a key in it need not be
// one that opens to be a secret.
internal static class PemText
{
    // Every form of one: PKCS#8, encrypted or not, RSA's and EC's.
    public static bool HoldsPrivateKey(string text) => text.Contains("PRIVATE KEY-----", StringComparison.Ordinal);
}
