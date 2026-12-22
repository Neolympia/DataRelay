using System.Globalization;

namespace DataRelay.WebStudio.Common;

// What the server answers when it says no. Code is what the page translates;
// Message is the same thing in English for logs and for whoever calls the API
// directly; Values fills the gaps a translation leaves, such as a length.
public sealed record Refusal(string Code, string Message, IReadOnlyDictionary<string, object>? Values = null)
{
    public IResult As(int status) => Results.Json(this, statusCode: status);

    // A wait in whole seconds, rounded up and never under one: rounded down,
    // or run out while the answer was made, it would say "come back now" to
    // a refusal.
    public static int WaitSeconds(TimeSpan wait) => Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds));

    // Too many wrong answers: the seconds to wait go in Values, which the
    // page counts down, and in Retry-After, which any other client can read.
    public static IResult TooManyAttempts(string code, string message, TimeSpan wait)
    {
        int seconds = WaitSeconds(wait);
        return new WithRetryAfter(
            new Refusal(code, message, new Dictionary<string, object> { ["seconds"] = seconds }).As(StatusCodes.Status429TooManyRequests),
            seconds);
    }

    private sealed class WithRetryAfter(IResult answer, int seconds) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            ArgumentNullException.ThrowIfNull(httpContext);
            httpContext.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
            return answer.ExecuteAsync(httpContext);
        }
    }
}
