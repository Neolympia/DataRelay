using System.Security.Claims;

namespace DataRelay.WebStudio.Common;

// What a signed-in caller may do at this moment, or null once their session,
// key or account is no longer good. The access setup says what that means,
// so the routes know nothing of accounts.
public delegate IReadOnlySet<Capability>? CapabilitiesNow(ClaimsPrincipal caller);
