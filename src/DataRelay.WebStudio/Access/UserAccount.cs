using System.Text.Json.Serialization;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Access;

// One account as the users file holds it. Stamp changes whenever something
// that decides access changes - the password, the role, the grants - and a
// session carrying an older stamp is refused, so taking a power away takes
// effect on the next request rather than when the session happens to expire.
// Language is the interface language the person chose, and Still whether
// their page is drawn without motion, whatever their computer asks; both
// follow them to any computer and decide nothing about access, so changing
// them keeps the stamp.
//
// A service account is a system rather than a person - a MES reading the
// state, say. It has no password and cannot sign in; it calls the API with
// one of its keys instead.
public sealed record UserAccount(
    string Name,
    [property: JsonRequired] Role Role,
    IReadOnlyList<Grant> Grants,
    string? PasswordHash,
    string Stamp,
    string? Language = null,
    IReadOnlyList<ApiKey>? Keys = null,
    bool Still = false)
{
    [JsonIgnore]
    public IReadOnlySet<Capability> Capabilities => RoleCapabilities.Of(Role, Grants);

    [JsonIgnore]
    public bool IsService => PasswordHash is null;

    // Whose password the data key is kept under, while it is: whoever may
    // turn that on or off.
    [JsonIgnore]
    public bool HoldsKeySlot => !IsService && Capabilities.Contains(Capability.ManageKeyPasswords);
}
