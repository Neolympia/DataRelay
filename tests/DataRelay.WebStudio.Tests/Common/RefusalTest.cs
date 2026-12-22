using System.Text.Json;
using DataRelay.WebStudio.Common;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DataRelay.WebStudio.Tests.Common;

public sealed class RefusalTest
{
    // An answer for too many attempts is a 429 that says the same wait in
    // its body and in Retry-After, in whole seconds rounded up and never
    // under one: tried with 45 s (45), 30.2 s (31), 0.2 s (1), 0 (1) and
    // -3 s (1). Rounded down, or run out while the answer was made, the wait
    // would tell a refused client to come back before the door opens, and it
    // would be refused again.
    [Theory]
    [InlineData(45.0, 45)]
    [InlineData(30.2, 31)]
    [InlineData(0.2, 1)]
    [InlineData(0.0, 1)]
    [InlineData(-3.0, 1)]
    public async Task TooManyAttempts_SaysTheWaitTwice_RoundedUp_NeverUnderOneSecond(double seconds, int said)
    {
        var context = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider(),
            Response = { Body = new MemoryStream() }
        };

        await Refusal.TooManyAttempts("unlock.shut", "Too many wrong answers.", TimeSpan.FromSeconds(seconds)).ExecuteAsync(context);

        context.Response.Body.Position = 0;
        using JsonDocument body = await JsonDocument.ParseAsync(context.Response.Body, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(StatusCodes.Status429TooManyRequests, context.Response.StatusCode);
        Assert.Equal(said.ToString(System.Globalization.CultureInfo.InvariantCulture), context.Response.Headers.RetryAfter.ToString());
        Assert.Equal(said, body.RootElement.GetProperty("values").GetProperty("seconds").GetInt32());
    }
}
