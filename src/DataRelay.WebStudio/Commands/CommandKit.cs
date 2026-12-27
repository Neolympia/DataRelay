using System.CommandLine;
using System.Text.Json;
using DataRelay.Engine.Logs;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Commands;

// What every command of the terminal shares: where DataRelay is, the
// terminal, the options to sign in and to answer in JSON, and how a failure
// becomes a message and an exit code.
public sealed class CommandKit(ChannelAddress address, Terminal terminal)
{
    private const string AccessPath = "/api/access";

    public Terminal Terminal { get; } = terminal;

    public Option<bool> Json { get; } = new("--json") { Description = "Write the route's answer as JSON, as DataRelay sent it." };

    public Option<string> AccountName { get; } = new("--account") { Description = "The DataRelay account to sign in as; asked when not given. Its password is always asked, without echo." };

    public Option<FileInfo> KeyFile { get; } = new("--key-file") { Description = "A file readable by its owner alone holding a service account's API key, to sign in with it instead." };

    // A command that signs in takes the options to say how.
    public RouteCommand SignsIn(RouteCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        command.Options.Add(AccountName);
        command.Options.Add(KeyFile);
        command.Validators.Add(result =>
        {
            if (result.GetResult(AccountName) is not null && result.GetResult(KeyFile) is not null)
            {
                result.AddError("Give --account or --key-file, not both.");
            }
        });
        return command;
    }

    // A command whose route asks for the account's own password again, or
    // refuses a service's key, takes --account alone.
    public RouteCommand SignsInByPassword(RouteCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        command.Options.Add(AccountName);
        return command;
    }

    public RouteCommand Answers(RouteCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        command.Options.Add(Json);
        return command;
    }

    // A command that reads one route and writes its answer, signed in as its
    // options say.
    public RouteCommand Reads(string name, string description, string path, Func<JsonElement, string> text)
    {
        RouteCommand command = Answers(SignsIn(new RouteCommand(name, description, $"GET {path}")));
        Runs(command, async (parsed, cancel) =>
        {
            await using StudioClient client = await SignedInAsync(parsed, cancel);
            await WriteAsync(parsed, await client.GetAsync(path, cancel), text);
        });
        return command;
    }

    // A command's work, its failure said on the error stream with its exit
    // code; stopped with Ctrl+C, it says so to a script, which must not take
    // a command cut short for one that was done. A failure is written out
    // whole even after Ctrl+C: a cancelled write would hide why it failed.
    public void Runs(RouteCommand command, Func<ParseResult, CancellationToken, Task> work)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(work);
        command.SetAction(async (parsed, cancel) =>
        {
            try
            {
                await work(parsed, cancel);
                return ExitCode.Done;
            }
            catch (CommandException failure)
            {
                await Terminal.Error.WriteLineAsync(VisibleText.Lines(failure.Message), CancellationToken.None);
                return failure.ExitCode;
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                return ExitCode.Interrupted;
            }
            catch (JsonException exception)
            {
                await Terminal.Error.WriteLineAsync($"DataRelay's answer could not be read: {VisibleText.Of(exception.Message)}", CancellationToken.None);
                return ExitCode.Fault;
            }
            catch (IOException exception)
            {
                await Terminal.Error.WriteLineAsync($"The answer could not be written out: {exception.Message}", CancellationToken.None);
                return ExitCode.Fault;
            }
        });
    }

    // DataRelay on the channel, checked before anything secret is asked or
    // sent, with what it says of itself.
    public async Task<(StudioClient Client, JsonElement Access)> ConnectAsync(CancellationToken cancel)
    {
        StudioClient client = StudioClient.Over(address);
        try
        {
            string access = await client.GetAsync(AccessPath, cancel);
            using JsonDocument document = JsonDocument.Parse(access);
            return (client, document.RootElement.Clone());
        }
        catch
        {
            await client.DisposeAsync();
            throw;
        }
    }

    // Signed in as the command's options say, once DataRelay is known to be
    // where an account can sign in.
    public async Task<StudioClient> SignedInAsync(ParseResult parsed, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        return (await SignedInAsync(() => AccountOf(parsed), account => account, cancel)).Client;
    }

    // Signed in with a name and a password, the password kept for the route
    // that asks for it again: typed seconds ago in this very command, it is
    // what the route would have the person type once more.
    public async Task<(StudioClient Client, Secret Password)> SignedInByPasswordAsync(ParseResult parsed, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        (StudioClient client, (string _, Secret password)) = await SignedInAsync(() => PasswordOf(parsed), ByPassword, cancel);
        return (client, password);
    }

    // What to sign in with, asked only once DataRelay is known to be where an
    // account can sign in, and given back with the session.
    private async Task<(StudioClient Client, T Given)> SignedInAsync<T>(Func<T> ask, Func<T, StudioClient.Account> account, CancellationToken cancel)
    {
        StudioClient client = await WithAccountsAsync(cancel);
        try
        {
            T given = ask();
            await client.SignInAsync(account(given), cancel);
            return (client, given);
        }
        catch
        {
            await client.DisposeAsync();
            throw;
        }
    }

    // DataRelay on the channel, once its accounts can be read and there is
    // one; nobody signed in.
    public async Task<StudioClient> WithAccountsAsync(CancellationToken cancel)
    {
        (StudioClient client, JsonElement access) = await ConnectAsync(cancel);
        if (WhyNoSignIn(access) is { } why)
        {
            await client.DisposeAsync();
            throw new CommandException(ExitCode.Declined, why);
        }

        return client;
    }

    // The JSON as the route sent it, or the text a person reads, made of
    // values that cannot act on the terminal: a station's name, a PLC's
    // certificate or a reason may be written by anybody.
    public async Task WriteAsync(ParseResult parsed, string answer, Func<JsonElement, string> text)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        ArgumentNullException.ThrowIfNull(text);
        if (parsed.GetValue(Json))
        {
            await Terminal.Out.WriteLineAsync(answer);
            return;
        }

        using JsonDocument json = Visible(answer);
        await Terminal.Out.WriteAsync(text(json.RootElement));
    }

    // A text the answer carries whole, written so it can be saved as it is:
    // on a screen, what would act there is made visible.
    public async Task WriteTextAsync(ParseResult parsed, string answer, Func<JsonElement, string> text)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        ArgumentNullException.ThrowIfNull(text);
        if (parsed.GetValue(Json))
        {
            await Terminal.Out.WriteLineAsync(answer);
            return;
        }

        using JsonDocument json = JsonDocument.Parse(answer);
        await Terminal.Out.WriteAsync(OnScreen(text(json.RootElement)));
    }

    public string OnScreen(string text) => Terminal.Screen ? VisibleText.Lines(text) : text;

    private static JsonDocument Visible(string answer)
    {
        using JsonDocument json = JsonDocument.Parse(answer);
        using var written = new MemoryStream();
        using (var writer = new Utf8JsonWriter(written))
        {
            WriteVisible(json.RootElement, writer);
        }

        return JsonDocument.Parse(written.ToArray());
    }

    private static void WriteVisible(JsonElement element, Utf8JsonWriter writer)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (JsonProperty property in element.EnumerateObject())
                {
                    writer.WritePropertyName(property.Name);
                    WriteVisible(property.Value, writer);
                }

                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (JsonElement item in element.EnumerateArray())
                {
                    WriteVisible(item, writer);
                }

                writer.WriteEndArray();
                break;
            case JsonValueKind.String:
                writer.WriteStringValue(VisibleText.Of(element.GetString()!));
                break;
            default:
                element.WriteTo(writer);
                break;
        }
    }

    // What a route that answers nothing did, as a person reads it; with
    // --json nothing, the exit code saying it was done.
    public async Task SayAsync(ParseResult parsed, string text)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        if (!parsed.GetValue(Json))
        {
            await Terminal.Out.WriteLineAsync(VisibleText.Lines(text));
        }
    }

    // A text an answer may leave out or set to null, as a person reads it.
    public static string TextOf(JsonElement element, string property, string none = "-") =>
        element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : none;

    // A flag an answer may leave out, false then.
    public static bool Yes(JsonElement element, string property) =>
        element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.True;

    // A key that will not open, as the page served meanwhile tells it; what
    // else stands in the way is the route's to say.
    public static bool KeyIsLost(JsonElement access) =>
        access.TryGetProperty("lostKey", out JsonElement lost) && lost.ValueKind == JsonValueKind.Object;

    // A key replaced, by a copy's or by starting over: where the old one went,
    // null when it is not kept, and, on the error stream, that the audit log could not say so, which
    // is no reason to do it again.
    public async Task KeyReplacedAsync(ParseResult parsed, string answer, Func<string?, string> text)
    {
        ArgumentNullException.ThrowIfNull(text);
        await WriteAsync(parsed, answer, replaced => text(replaced.GetProperty("setAsideIn").GetString()) + Environment.NewLine);
        using JsonDocument json = JsonDocument.Parse(answer);
        if (json.RootElement.TryGetProperty("notRecorded", out JsonElement why) && why.ValueKind == JsonValueKind.String)
        {
            await Terminal.Error.WriteLineAsync($"The audit log could not record it ({VisibleText.Of(why.GetString()!)}).");
        }
    }

    private StudioClient.Account AccountOf(ParseResult parsed) =>
        parsed.GetValue(KeyFile) is { } keyFile
            ? StudioClient.Account.WithKey(Commands.KeyFile.Read(keyFile.FullName))
            : ByPassword(PasswordOf(parsed));

    private static StudioClient.Account ByPassword((string Name, Secret Password) typed) =>
        StudioClient.Account.WithPassword(typed.Name, typed.Password);

    private (string Name, Secret Password) PasswordOf(ParseResult parsed)
    {
        string name = AskName(parsed.GetValue(AccountName), "Account: ");
        Secret password = Terminal.AskPassword($"Password of {name}: ");
        return (name, password);
    }

    // An account's name, given or asked; an empty one is refused before its
    // password is asked, so nobody types one in vain.
    public string AskName(string? given, string question) =>
        (given ?? Terminal.AskLine(question)) is { Length: > 0 } name
            ? name
            : throw new CommandException(ExitCode.Refused, "No account name was given.");

    // The phases of the start where nobody signs in, nor makes the first
    // account, as the page tells them from the same answer.
    public static string? WhyNotNow(JsonElement access)
    {
        if (access.TryGetProperty("locked", out JsonElement locked) && locked.ValueKind == JsonValueKind.Object)
        {
            return "DataRelay's data key is locked under the administrators' passwords: unlock it first.";
        }

        if (access.TryGetProperty("lostKey", out JsonElement lost) && lost.ValueKind == JsonValueKind.Object)
        {
            return "DataRelay's data key will not open: put a key copy back or start over first.";
        }

        return access.TryGetProperty("restarting", out JsonElement restarting) && restarting.ValueKind == JsonValueKind.True
            ? "DataRelay is restarting to put a restored snapshot in place: try again in a moment."
            : null;
    }

    private static string? WhyNoSignIn(JsonElement access) =>
        WhyNotNow(access) ?? (access.TryGetProperty("setupRequired", out JsonElement setup) && setup.ValueKind == JsonValueKind.True
            ? "No account exists yet: make the first one with DataRelay setup."
            : null);
}
