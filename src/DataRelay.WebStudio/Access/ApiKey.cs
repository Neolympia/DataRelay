using System.Security.Cryptography;
using System.Text;

namespace DataRelay.WebStudio.Access;

// A service account's key, as the file keeps it: never the key itself, only
// a hash. A key is 256 random bits, so unlike a password it needs no slow
// hash to resist guessing - and it is checked on every call a system makes,
// where a slow hash would spend the CPU on nothing. Id is how the key is
// found without trying every hash; it is part of the key and no secret.
public sealed record ApiKey(string Id, string Hash, string Label, DateTimeOffset Created)
{
    public const int LongestLabel = 64;

    private const string Prefix = "drk_";

    // Returns the key to hand over once, and the record to keep.
    public static (string Key, ApiKey Record) Create(string label, DateTimeOffset now)
    {
        string id = Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();
        string secret = Base64Url(RandomNumberGenerator.GetBytes(32));
        return ($"{Prefix}{id}_{secret}", new ApiKey(id, HashOf(secret), label, now));
    }

    // Splits a presented key into its id and secret, or says it is not one.
    public static bool TryParse(string? key, out string id, out string secret)
    {
        id = secret = string.Empty;
        if (key is null || !key.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        int separator = key.IndexOf('_', Prefix.Length);
        if (separator < 0)
        {
            return false;
        }

        id = key[Prefix.Length..separator];
        secret = key[(separator + 1)..];
        return id.Length > 0 && secret.Length > 0;
    }

    public bool Matches(string secret)
    {
        ArgumentNullException.ThrowIfNull(secret);
        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(HashOf(secret)),
            Encoding.ASCII.GetBytes(Hash));
    }

    private static string HashOf(string secret) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
