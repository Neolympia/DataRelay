using System.Text.Json;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.KeyCopy;

// What a request for either kind of copy has to bring, read the same way.
public static class CopyRequest
{
    // Null when the password may protect a copy. The password is judged before
    // anything is read, with the account's name and this computer's among the
    // words a guesser tries first.
    public static IResult? PasswordRefusal(string? password, HttpContext context, string code, string what)
    {
        ArgumentNullException.ThrowIfNull(context);

        IReadOnlyList<CopyPasswordProblem> problems = string.IsNullOrEmpty(password)
            ? [CopyPasswordProblem.TooShort]
            : CopyPassword.Problems(new Secret(password), [context.User.Identity?.Name ?? string.Empty, Environment.MachineName]);
        return problems.Count == 0
            ? null
            : new Refusal(
                code,
                $"The password breaks the rules of {what}: " + string.Join(", ", problems) + ".",
                new Dictionary<string, object> { ["problems"] = problems.Select(problem => JsonNamingPolicy.CamelCase.ConvertName(problem.ToString())).ToArray() })
                .As(StatusCodes.Status400BadRequest);
    }

    // The file as the request brings it, in base64; null when that is not what
    // it brought.
    public static byte[]? FileFrom(string? base64)
    {
        if (string.IsNullOrEmpty(base64))
        {
            return null;
        }

        try
        {
            return Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
