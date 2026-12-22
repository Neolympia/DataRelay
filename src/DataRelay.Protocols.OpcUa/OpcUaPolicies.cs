using DataRelay.Engine.Pieces;
using Opc.Ua;

namespace DataRelay.Protocols.OpcUa;

// The policies a station may ask for, by the names OPC UA gives them on the
// wire, and how well each protects the link. A server's endpoint is one a
// station can use only if it signs and encrypts, over the one transport the
// engine speaks. Which policies an S7-1500 lists is not yet confirmed on a
// controller.
internal static class OpcUaPolicies
{
    // Strongest first, the order the page offers them in. Aes256Sha256RsaPss
    // uses SHA-256 in every step, RSA-PSS signatures included;
    // Basic256Sha256 keeps SHA-1 inside RSA-OAEP, where it wraps the keys;
    // Aes128Sha256RsaOaep does the same with a 128-bit symmetric key.
    public static IReadOnlyDictionary<OpcUaSecurityPolicy, ProtectionLevel> Protection { get; } = new Dictionary<OpcUaSecurityPolicy, ProtectionLevel>
    {
        [OpcUaSecurityPolicy.Aes256Sha256RsaPss] = ProtectionLevel.Highest,
        [OpcUaSecurityPolicy.Basic256Sha256] = ProtectionLevel.High,
        [OpcUaSecurityPolicy.Aes128Sha256RsaOaep] = ProtectionLevel.Standard
    };

    public static string Uri(OpcUaSecurityPolicy policy) => policy switch
    {
        OpcUaSecurityPolicy.Basic256Sha256 => SecurityPolicies.Basic256Sha256,
        OpcUaSecurityPolicy.Aes128Sha256RsaOaep => SecurityPolicies.Aes128_Sha256_RsaOaep,
        OpcUaSecurityPolicy.Aes256Sha256RsaPss => SecurityPolicies.Aes256_Sha256_RsaPss,
        _ => throw new ArgumentOutOfRangeException(nameof(policy), policy, "Not a policy the validator lets through.")
    };

    public static bool Usable(EndpointDescription endpoint, string policyUri) =>
        endpoint.SecurityMode == MessageSecurityMode.SignAndEncrypt
        && string.Equals(endpoint.SecurityPolicyUri, policyUri, StringComparison.Ordinal)
        && endpoint.EndpointUrl is { } url
        && url.StartsWith(OpcUaProtocol.Scheme, StringComparison.Ordinal);

    // The policies a station could connect with among a server's endpoints,
    // strongest first.
    public static IReadOnlyList<string> Offered(ArrayOf<EndpointDescription> endpoints) =>
        [.. Protection.Keys.Where(policy => endpoints.Contains(endpoint => Usable(endpoint, Uri(policy)))).Select(policy => policy.ToString())];
}
