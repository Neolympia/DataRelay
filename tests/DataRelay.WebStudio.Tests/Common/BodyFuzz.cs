using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using CsCheck;
using Xunit;

namespace DataRelay.WebStudio.Tests.Common;

// Bodies edited from one a route takes, each sent to it with the studio's
// header, and the first answer that is neither below 500 nor a refusal naming
// the fault the studio met: an exception nobody answered.
internal static class BodyFuzz
{
    // What CsCheck found, the route and the smallest body that shows it; null
    // when every body was answered.
    public static async Task<string?> FailureAsync(HttpClient client, HttpMethod method, string path, string seed, CancellationToken ct)
    {
        try
        {
            await JsonFuzz.Edited([seed]).SampleAsync(async body =>
            {
                using var request = new HttpRequestMessage(method, path) { Content = new StringContent(body, Encoding.UTF8, new MediaTypeHeaderValue("application/json")) };
                using HttpResponseMessage response = await client.SendAsync(request, ct);
                string answer = await response.Content.ReadAsStringAsync(ct);
                Assert.True((int)response.StatusCode < 500 || IsRefusal(answer), $"{(int)response.StatusCode}: {answer}");
            }, iter: 200, threads: 1);
            return null;
        }
        catch (CsCheckException ex)
        {
            return $"{method} {path}: {ex.Message}";
        }
    }

    private static bool IsRefusal(string answer)
    {
        try
        {
            using var refusal = JsonDocument.Parse(answer);
            return refusal.RootElement.TryGetProperty("code", out JsonElement code) && code.GetString() is { Length: > 0 };
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
