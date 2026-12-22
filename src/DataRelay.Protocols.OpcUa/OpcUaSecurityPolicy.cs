namespace DataRelay.Protocols.OpcUa;

// Message security mode is always SignAndEncrypt, the product's answer to the
// Machinery Regulation's cybersecurity requirements for the controller link,
// so only the policy is configurable. None exists here so that a
// configuration asking for it gets a clear refusal rather than a silent
// fallback.
public enum OpcUaSecurityPolicy
{
    None,
    Basic256Sha256,
    Aes128Sha256RsaOaep,
    Aes256Sha256RsaPss
}
