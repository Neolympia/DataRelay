using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace DataRelay.WebStudio.Access;

// How a system signs in: "Authorization: Bearer drk_..." on every call. The
// key is looked up afresh each time, so a revoked key stops working on the
// very next request, with no session to wait out.
public sealed class ApiKeyHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    UserStore users)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "ApiKey";

    private const string Bearer = "Bearer ";

    public static bool Presents(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Headers.Authorization.ToString().StartsWith(Bearer, StringComparison.OrdinalIgnoreCase);
    }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Presents(Request))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        string key = Request.Headers.Authorization.ToString()[Bearer.Length..].Trim();
        if (users.Authenticate(key) is not var (account, id))
        {
            return Task.FromResult(AuthenticateResult.Fail("Unknown or revoked key."));
        }

        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(AccessSetup.PrincipalFor(account, id), SchemeName)));
    }
}
