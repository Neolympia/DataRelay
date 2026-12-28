using System.Net;
using System.Text;
using DataRelay.WebStudio.Commands;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace DataRelay.WebStudio.Tests.Commands;

// How a route's refusal becomes a command's exit code and message.
public sealed class StudioClientTest
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // A value put in a route's path stays one segment whatever it holds, and
    // "." and "..", which an address drops, are refused before anything is
    // sent. Risk: a command about one station or account that reaches
    // another route.
    [Fact]
    public void AValueInAPath_StaysInItsPlace()
    {
        Assert.Equal("/api/online/a%2Fb%20..%3F/take-offline", StudioClient.PathOf("/api/online/{name}/take-offline", "a/b ..?"));
        foreach (string dots in new[] { ".", ".." })
        {
            Assert.Equal(ExitCode.Refused, Assert.Throws<CommandException>(() => StudioClient.PathOf("/api/online/{name}/take-offline", dots)).ExitCode);
        }
    }

    // A route's no keeps its own message and gets the code a script reads: 401
    // is not signed in, a 403 without a refusal is the account's role, a 503
    // is a refusal of the moment, a 500 or another 5xx that says nothing is a
    // fault, any other refusal is declined, and a gateway's 502 or 504 that
    // says why (a PLC that does not answer) is included; a wait the route asks
    // for is added to its message, and problems of a shape not foreseen are
    // written as they came. A script that took a fault for a refusal, or the
    // reverse, would retry what will never pass or give up on what would.
    [Fact]
    public async Task EachAnswer_HasItsCode_AndKeepsTheRoutesMessage()
    {
        (int, string) wrong = await FailureAsync(HttpStatusCode.Unauthorized, """{"code":"access.wrong","message":"Wrong name or password."}""");
        (int, string) roles = await FailureAsync(HttpStatusCode.Forbidden, "");
        (int, string) busy = await FailureAsync(HttpStatusCode.ServiceUnavailable, "");
        (int, string) broken = await FailureAsync(HttpStatusCode.InternalServerError, "");
        (int, string) silent = await FailureAsync(HttpStatusCode.BadGateway, "");
        (int, string) shapeless = await FailureAsync(HttpStatusCode.UnprocessableEntity, """{"errors":["a bare text",{"code":"x"}]}""");
        (int, string) plc = await FailureAsync(HttpStatusCode.GatewayTimeout, """{"code":"browse.timedOut","message":"The PLC did not answer in time."}""");
        (int, string) waiting = await FailureAsync(HttpStatusCode.TooManyRequests, """{"code":"unlock.wait","message":"Too many wrong answers."}""", retryAfter: 30);

        Assert.Equal((ExitCode.NotSignedIn, "Wrong name or password."), wrong);
        Assert.Equal(ExitCode.Forbidden, roles.Item1);
        Assert.Equal((ExitCode.Declined, "DataRelay cannot do it right now."), busy);
        Assert.Equal(ExitCode.Fault, broken.Item1);
        Assert.Equal(ExitCode.Fault, silent.Item1);
        Assert.Equal((ExitCode.Declined, "The PLC did not answer in time."), plc);
        Assert.Equal((ExitCode.Declined, $"a bare text{Environment.NewLine}{{\"code\":\"x\"}}"), shapeless);
        Assert.Equal((ExitCode.Declined, "Too many wrong answers. Try again in 30 s."), waiting);
    }

    // What a refusal quotes of somebody else's cannot make up a line: each
    // problem is one line, the line's ends inside it written as codes, and so
    // is a refusal's message. Risk: a station's text writing, on the screen of
    // the administrator who looks at it, a line DataRelay never said.
    [Fact]
    public async Task WhatARefusalQuotes_StaysOnItsLine()
    {
        (int, string) message = await FailureAsync(HttpStatusCode.Conflict, """{"message":"'a\u000aIt is applied.' is taken."}""");
        (int, string) problems = await FailureAsync(HttpStatusCode.UnprocessableEntity, """{"errors":[{"path":"name","message":"'a\u000db'"},{"message":"'c\u001b[1A'"}]}""");

        Assert.Equal(@"'a\nIt is applied.' is taken.", message.Item2);
        Assert.Equal($@"name: 'a\rb'{Environment.NewLine}'c\u001B[1A'", problems.Item2);
    }

    // A redirect is not followed: the answer of the route that redirected is
    // the answer, taken as a refusal, and the place it points to is never asked.
    // Tried against a server of its own on a channel of its own that redirects
    // one route to another and counts the asks of the second. A client that
    // followed would send its key or its session to wherever an answer pointed,
    // and a command would do something its route never said.
    [Fact]
    public async Task ARedirect_IsNotFollowed()
    {
        string data = Directory.CreateTempSubdirectory("datarelay-redirect-").FullName;
        try
        {
            LocalChannel channel = LocalChannel.Of(data);
            int followed = 0;
            WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
            channel.Prepare(builder.WebHost);
            builder.WebHost.ConfigureKestrel(kestrel => channel.ListenOn(kestrel));
            await using WebApplication app = builder.Build();
            app.MapGet("/api/start", () => Results.Redirect("/api/elsewhere"));
            app.MapGet("/api/elsewhere", () =>
            {
                followed++;
                return Results.Ok();
            });
            await app.StartAsync(Ct);

            await using StudioClient client = StudioClient.Over(channel.Address);
            await Assert.ThrowsAsync<CommandException>(() => client.GetAsync("/api/start", Ct));
            await app.StopAsync(Ct);

            Assert.Equal(0, followed);
        }
        finally
        {
            Directory.Delete(data, recursive: true);
        }
    }

    private static async Task<(int, string)> FailureAsync(HttpStatusCode status, string body, int? retryAfter = null)
    {
        using var answer = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        if (retryAfter is { } seconds)
        {
            answer.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(seconds));
        }

        CommandException failure = await StudioClient.FailureAsync(answer, Ct);
        return (failure.ExitCode, failure.Message);
    }
}
