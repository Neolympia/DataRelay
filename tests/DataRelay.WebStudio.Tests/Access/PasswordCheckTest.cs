using System.Net;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Hosting;
using DataRelay.WebStudio.Tests.Hosting;
using Xunit;

namespace DataRelay.WebStudio.Tests.Access;

public sealed class PasswordCheckTest
{
    // A right password clears the count of wrong ones for its name, so wrong
    // passwords that were spread over several addresses before it do not add up
    // with those after it: one fewer than the name's limit, a sign-in that
    // succeeds, one more wrong password, and the name is still open to its
    // owner. Without the clearing, a person who mistyped now and then over a
    // day would find their name shut by guesses they did not make. Each try
    // comes from an address of its own, so only the name's count can shut it.
    [Fact]
    public async Task ARightPassword_ClearsTheNamesWrongOnes()
    {
        await using StudioHost host = await StudioHost.StartAsync(proxies: TrustedProxies.Parse("127.0.0.1", out _));
        await host.AdminAsync();
        int next = 1;

        for (int wrong = 1; wrong < SignInThrottle.AllowedForName; wrong++)
        {
            await SignInAsync(host, "a wrong guess", next++);
        }

        HttpResponseMessage right = await SignInAsync(host, StudioHost.AdminPassword, next++);
        HttpResponseMessage oneMore = await SignInAsync(host, "a wrong guess", next++);
        HttpResponseMessage owner = await SignInAsync(host, StudioHost.AdminPassword, next++);

        Assert.Equal(HttpStatusCode.OK, right.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, oneMore.StatusCode);
        Assert.Equal(HttpStatusCode.OK, owner.StatusCode);
    }

    // A right password also clears the wrong ones typed for its name at the
    // same address: one fewer than would shut it, a sign-in, as many again, and
    // the person still gets in. Risk: somebody who mistypes now and then on
    // their own computer is shut out by slips made before they last got in.
    [Fact]
    public async Task ARightPassword_ClearsTheWrongOnesTypedBeforeIt()
    {
        await using StudioHost host = await StudioHost.StartAsync(proxies: TrustedProxies.Parse("127.0.0.1", out _));
        await host.AdminAsync();

        for (int round = 0; round < 2; round++)
        {
            for (int wrong = 1; wrong < SignInThrottle.AllowedForNameFromAddress; wrong++)
            {
                await SignInAsync(host, "a wrong guess", client: 1);
            }

            HttpResponseMessage right = await SignInAsync(host, StudioHost.AdminPassword, client: 1);
            Assert.Equal(HttpStatusCode.OK, right.StatusCode);
        }
    }

    // Wrong passwords sent all together are checked no more times than sent
    // one after the other: as many as a name may get wrong there, and the
    // others are answered with the lock, unchecked, so the log holds that
    // many wrong passwords and no more. Risk: checking takes a while and
    // counts at its end, so a guesser with many connections would try as many
    // passwords as they like before the first one shuts the door.
    [Fact]
    public async Task WrongPasswordsSentTogether_AreHeldToTheSameNumber()
    {
        await using StudioHost host = await StudioHost.StartAsync(proxies: TrustedProxies.Parse("127.0.0.1", out _));
        await host.AdminAsync();

        HttpResponseMessage[] answers = await Task.WhenAll(Enumerable.Range(0, 30).Select(_ => SignInAsync(host, "a wrong guess", client: 1)));

        Assert.All(answers, answer => Assert.True(answer.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.TooManyRequests));
        IReadOnlyList<AuditEntry> log = await host.Audit.FindAsync(new AuditQuery(), TestContext.Current.CancellationToken);
        Assert.Equal(SignInThrottle.AllowedForNameFromAddress, log.Count(entry => entry.Action == AuditAction.WrongPassword));
    }

    // Right passwords sent together from one address, more than may go wrong,
    // all sign in: they wait for their turn instead of being refused. Risk: a
    // shift of operators behind one address, signing in at the same moment,
    // told that somebody is guessing passwords.
    [Fact]
    public async Task RightPasswordsSentTogether_AllSignIn()
    {
        await using StudioHost host = await StudioHost.StartAsync(proxies: TrustedProxies.Parse("127.0.0.1", out _));
        await host.AdminAsync();

        HttpResponseMessage[] answers = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => SignInAsync(host, StudioHost.AdminPassword, client: 1)));

        Assert.All(answers, answer => Assert.Equal(HttpStatusCode.OK, answer.StatusCode));
    }

    // Over loopback an address has no limit of its own: wrong passwords typed
    // on this computer for as many names as would shut an address on the
    // network leave another name open from the same computer. Risk: every
    // local account shares the one loopback address, so a single user would
    // shut the page to everybody on the machine.
    [Fact]
    public async Task OverLoopback_WrongPasswordsForManyNames_LeaveAnotherOpen()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        await host.AdminAsync();

        for (int wrong = 0; wrong < SignInThrottle.AllowedFromAddress; wrong++)
        {
            await StudioHost.PostAsync(host.NewClient(), "/api/access/sign-in", new { name = $"guess{wrong}", password = "a wrong guess" });
        }

        HttpResponseMessage admin = await StudioHost.PostAsync(host.NewClient(), "/api/access/sign-in", new { name = StudioHost.AdminName, password = StudioHost.AdminPassword });

        Assert.Equal(HttpStatusCode.OK, admin.StatusCode);
    }

    // A loopback request a proxy marked as forwarded, with no proxy declared,
    // keeps the address's one count for every name: wrong passwords for
    // different names add up and shut them all. Risk: an undeclared proxy on
    // this computer carries the whole network over loopback, and counting by
    // name there would give a guesser the address's limit for every account.
    [Fact]
    public async Task ThroughAnUndeclaredProxy_WrongPasswordsForAnyNames_AddUp()
    {
        await using StudioHost host = await StudioHost.StartAsync(https: true);
        await host.AdminAsync();

        for (int wrong = 0; wrong < SignInThrottle.AllowedFromAddress; wrong++)
        {
            await StudioHost.PostAsync(host.NewHttpsClient(), "/api/access/sign-in", new { name = $"guess{wrong}", password = "a wrong guess" }, forwardedFor: "10.9.9.9");
        }

        HttpResponseMessage admin = await StudioHost.PostAsync(
            host.NewHttpsClient(), "/api/access/sign-in", new { name = StudioHost.AdminName, password = StudioHost.AdminPassword }, forwardedFor: "10.9.9.9");

        Assert.Equal(HttpStatusCode.TooManyRequests, admin.StatusCode);
    }

    private static async Task<HttpResponseMessage> SignInAsync(StudioHost host, string password, int client)
    {
        return await StudioHost.PostAsync(
            host.NewClient(), "/api/access/sign-in", new { name = StudioHost.AdminName, password }, forwardedFor: $"10.7.0.{client}", forwardedProto: "https");
    }
}
