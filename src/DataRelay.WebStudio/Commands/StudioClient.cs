using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using DataRelay.Engine.Logs;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Commands;

// A command's way to DataRelay: the studio's own routes over the local
// channel, so a command decides nothing a route does not and is refused what
// the page would be. A session lives in memory for one command and is closed
// at its end; a key is sent with every request, as any system sends it.
public sealed partial class StudioClient : IAsyncDisposable
{
    private const string SignInPath = "/api/access/sign-in";
    private const string SignOutPath = "/api/access/sign-out";

    private readonly HttpClient _http;

    // The studio's wire format (StateJson), so a role is sent by its name as
    // the page sends it, and an answer read as the page reads it.
    public static JsonSerializerOptions Wire { get; } = WireFormat();
    private bool _session;

    private StudioClient(HttpClient http) => _http = http;

    public static StudioClient Over(ChannelAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
#pragma warning disable CA2000 // the client disposes its handlers
        var handler = new SocketsHttpHandler
        {
            ConnectCallback = (_, cancel) => ChannelConnector.ConnectAsync(address, cancel),
            CookieContainer = new CookieContainer(),
            AllowAutoRedirect = false
        };
        var http = new HttpClient(new SessionProofHandler(handler)) { BaseAddress = new Uri("http://localhost") };
#pragma warning restore CA2000
        http.DefaultRequestHeaders.Add(StudioRequestsOnly.Header, "command");
        return new StudioClient(http);
    }

    public async Task SignInAsync(Account account, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(account);
        if (account.Key is { } key)
        {
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key.Reveal());
            return;
        }

        var credentials = new AccessEndpoints.Credentials { Name = account.Name, Password = account.Password!.Reveal() };
        using HttpResponseMessage answer = await SendAsync(() => _http.PostAsJsonAsync(SignInPath, credentials, Wire, cancel), cancel);
        if (!answer.IsSuccessStatusCode)
        {
            CommandException refused = await FailureAsync(answer, cancel);
            throw new CommandException(ExitCode.NotSignedIn, refused.Message);
        }

        _session = true;
    }

    // A route's answer as JSON text, as the route wrote it; empty when it
    // wrote none.
    public Task<string> GetAsync(string path, CancellationToken cancel) =>
        AnswerAsync(() => _http.GetAsync(new Uri(path, UriKind.Relative), cancel), cancel);

    public Task<string> PostAsync(string path, object? body, CancellationToken cancel) =>
        AnswerAsync(() => _http.PostAsJsonAsync(path, body, Wire, cancel), cancel);

    // A route that answers with a file, as the page downloads it.
    public Task<byte[]> PostForFileAsync(string path, object? body, CancellationToken cancel) =>
        AnswerAsync(() => _http.PostAsJsonAsync(path, body, Wire, cancel), content => content.ReadAsByteArrayAsync(cancel), cancel);

    public Task<string> PutAsync(string path, object? body, CancellationToken cancel) =>
        AnswerAsync(() => _http.PutAsJsonAsync(path, body, Wire, cancel), cancel);

    public Task<string> DeleteAsync(string path, CancellationToken cancel) =>
        AnswerAsync(() => _http.DeleteAsync(new Uri(path, UriKind.Relative), cancel), cancel);

    // A route as the route table writes it ("/api/users/{name}/keys"), each
    // value put in its place in order and kept whole whatever it holds: the
    // same text a command mirrors is the one it sends. "." and ".." are
    // refused: an address drops them, and the request would go to another
    // route.
    public static string PathOf(string route, params string[] values)
    {
        ArgumentNullException.ThrowIfNull(route);
        ArgumentNullException.ThrowIfNull(values);
        int next = 0;
        string path = RouteValue().Replace(route, _ => next < values.Length
            ? SegmentOf(values[next++])
            : throw new ArgumentException($"{route} takes more values than given.", nameof(values)));
        return next == values.Length ? path : throw new ArgumentException($"{route} takes fewer values than given.", nameof(values));
    }

    private static string SegmentOf(string value) => value is "." or ".."
        ? throw new CommandException(ExitCode.Refused, $"Nothing can be named '{value}'.")
        : Uri.EscapeDataString(value);

    // Where the first account is made, a session is opened for it, as on the
    // page; the command closes it like any other.
    public void SessionOpened() => _session = true;

    public async ValueTask DisposeAsync()
    {
        if (_session)
        {
            // Briefly: after Ctrl+C the process is given two seconds to end.
            using var brief = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            try
            {
                using HttpResponseMessage _ = await _http.PostAsync(new Uri(SignOutPath, UriKind.Relative), null, brief.Token);
            }
            catch (Exception exception) when (exception is HttpRequestException or CommandException or TaskCanceledException)
            {
                // The session ends on its own; DataRelay stopping meanwhile
                // is no reason to hide what the command did.
            }
        }

        _http.Dispose();
    }

    [GeneratedRegex(@"\{[^}]+\}")]
    private static partial Regex RouteValue();

    private static JsonSerializerOptions WireFormat()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        StateJson.Configure(options);
        return options;
    }

    private static Task<string> AnswerAsync(Func<Task<HttpResponseMessage>> send, CancellationToken cancel) =>
        AnswerAsync(send, content => content.ReadAsStringAsync(cancel), cancel);

    private static async Task<T> AnswerAsync<T>(Func<Task<HttpResponseMessage>> send, Func<HttpContent, Task<T>> read, CancellationToken cancel)
    {
        using HttpResponseMessage answer = await SendAsync(send, cancel);
        if (!answer.IsSuccessStatusCode)
        {
            throw await FailureAsync(answer, cancel);
        }

        return await read(answer.Content);
    }

    // A failure of the channel itself comes wrapped by the HTTP client, and
    // its timeout as a cancellation nobody asked for.
    private static async Task<HttpResponseMessage> SendAsync(Func<Task<HttpResponseMessage>> send, CancellationToken cancel)
    {
        try
        {
            return await send();
        }
        catch (HttpRequestException exception) when (exception.InnerException is CommandException failure)
        {
            throw failure;
        }
        catch (HttpRequestException exception)
        {
            throw new CommandException(ExitCode.Unreachable, $"DataRelay stopped answering: {exception.Message}");
        }
        catch (TaskCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new CommandException(ExitCode.Unreachable, "DataRelay did not answer in time.");
        }
    }

    // What the route said, as its exit code and message: a refusal's own
    // English message (Refusal), or a problem's detail; a refusal of the
    // account's role carries no body. A gateway's answer that says why, as a
    // PLC that does not answer, is a refusal the route foresaw, not a fault.
    public static async Task<CommandException> FailureAsync(HttpResponseMessage answer, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(answer);
        string body = await answer.Content.ReadAsStringAsync(cancel);
        string? said = Said(body);
        string? code = CodeOf(body);
        if (answer.Headers.RetryAfter?.Delta is { } wait)
        {
            said = $"{said} Try again in {Math.Ceiling(wait.TotalSeconds).ToString(CultureInfo.InvariantCulture)} s.".Trim();
        }

        return answer.StatusCode switch
        {
            HttpStatusCode.Unauthorized => new CommandException(ExitCode.NotSignedIn, said ?? "DataRelay did not take the account's name and password, or its key."),
            HttpStatusCode.Forbidden when said is null => new CommandException(ExitCode.Forbidden, "The account's role and permissions do not allow this."),
            HttpStatusCode.ServiceUnavailable => new CommandException(ExitCode.Declined, said ?? "DataRelay cannot do it right now."),
            HttpStatusCode.InternalServerError => new CommandException(ExitCode.Fault, said ?? $"DataRelay failed to answer ({(int)answer.StatusCode})."),
            >= HttpStatusCode.InternalServerError when said is null => new CommandException(ExitCode.Fault, $"DataRelay failed to answer ({(int)answer.StatusCode})."),
            _ => new CommandException(ExitCode.Declined, said ?? $"DataRelay refused it ({(int)answer.StatusCode}).", code)
        };
    }

    // A refusal's code, which only a refusal carries.
    private static string? CodeOf(string body)
    {
        try
        {
            using JsonDocument json = JsonDocument.Parse(body);
            return json.RootElement.ValueKind == JsonValueKind.Object
                && json.RootElement.TryGetProperty("code", out JsonElement code)
                && code.ValueKind == JsonValueKind.String
                ? code.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // A refusal's message, a problem's detail, or the problems a change to a
    // station lists instead, each with the field it is about and on a line of
    // its own: they quote what others wrote, which may hold a line's end.
    private static string? Said(string body)
    {
        try
        {
            using JsonDocument json = JsonDocument.Parse(body);
            JsonElement root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if ((root.TryGetProperty("message", out JsonElement text) || root.TryGetProperty("detail", out text)) && text.ValueKind == JsonValueKind.String)
            {
                return VisibleText.Of(text.GetString()!);
            }

            return root.TryGetProperty("errors", out JsonElement errors) && errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() > 0
                ? string.Join(Environment.NewLine, errors.EnumerateArray().Select(Problem))
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // A problem of a station as the page shows it beside its field; one about
    // the whole file names none. Any other shape is written as it came, rather
    // than stopping the command that was to report it.
    public static string Problem(JsonElement problem)
    {
        if (problem.ValueKind != JsonValueKind.Object
            || !problem.TryGetProperty("message", out JsonElement message)
            || message.ValueKind != JsonValueKind.String
            || message.GetString() is not { } text)
        {
            return VisibleText.Of(problem.ToString());
        }

        return problem.TryGetProperty("path", out JsonElement path) && path.ValueKind == JsonValueKind.String && path.GetString() is { Length: > 0 } field && field != "$"
            ? VisibleText.Of($"{field}: {text}")
            : VisibleText.Of(text);
    }

    // Who a command signs in as: an account's name and password, or a
    // service account's key.
    public sealed class Account
    {
        private Account(string? name, Secret? password, Secret? key)
        {
            Name = name;
            Password = password;
            Key = key;
        }

        public string? Name { get; }

        public Secret? Password { get; }

        public Secret? Key { get; }

        public static Account WithPassword(string name, Secret password) => new(name, password, null);

        public static Account WithKey(Secret key) => new(null, null, key);
    }
}
