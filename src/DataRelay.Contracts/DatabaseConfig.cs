using System.Text.Json;
using System.Text.Json.Serialization;

namespace DataRelay.Contracts;

// A station's "database" part: the credential its procedures connect with,
// whatever the database, and one section named by the provider that runs
// them, kept as written. Credential names a credential, it never carries
// one: configuration travels through the audit trail, which is append-only
// by design, and a password written there could never be redacted
// afterwards. Every key of the part other than the credential is a section.
public sealed record DatabaseConfig(string? Credential)
{
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Sections { get; init; }
}
