using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Commands;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Hosting;

namespace DataRelay.WebStudio.Tests.Hosting;

// A client that reaches DataRelay over its local channel the way the
// terminal's commands do (ChannelConnector), for tests that send requests of
// their own.
internal static class ChannelClient
{
    public static HttpClient For(LocalChannel channel)
    {
        ArgumentNullException.ThrowIfNull(channel);
#pragma warning disable CA2000 // The client disposes its handlers
        var handler = new SocketsHttpHandler { ConnectCallback = (_, cancel) => ChannelConnector.ConnectAsync(channel.Address, cancel) };
        var client = new HttpClient(new SessionProofHandler(handler)) { BaseAddress = new Uri("http://localhost") };
#pragma warning restore CA2000
        client.DefaultRequestHeaders.Add(StudioRequestsOnly.Header, "1");
        return client;
    }

    // An unlock of a locked start, as Mario.
    public static async Task<HttpResponseMessage> UnlockAsync(HttpClient client, Secret password, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(password);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/unlock") { Content = JsonContent.Create(new { name = "Mario", password = password.Reveal() }) };
        return await client.SendAsync(request, cancel);
    }

    // The answer to send once the channel listens: a start opens it a moment
    // after it begins, and running, the start, failing first says why.
    public static async Task<HttpResponseMessage> WhenListeningAsync(Func<Task<HttpResponseMessage>> send, Task running, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(send);
        ArgumentNullException.ThrowIfNull(running);
        while (true)
        {
            if (running.IsCompleted)
            {
                await running;
                throw new InvalidOperationException("The start ended before its channel answered.");
            }

            try
            {
                return await send();
            }
            catch (HttpRequestException)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(50), cancel);
            }
        }
    }
}
