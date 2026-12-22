using System.CommandLine;
using System.Text.Json;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Commands;

// DataRelay credentials: the databases' connection strings DataRelay keeps
// sealed, listed without their values, set or removed while it runs. The
// value is asked without echo, or read from the input, never taken from the
// arguments, which other accounts on the computer can read.
public static class CredentialsCommand
{
    private const string Path = "/api/credentials";
    private const string OneRoute = "/api/credentials/{name}";

    public static RouteCommand Make(CommandKit kit)
    {
        ArgumentNullException.ThrowIfNull(kit);
        return new RouteCommand("credentials", "List the databases' credentials, see whether their databases answer, set one or remove it.")
        {
            kit.Reads("list", "List the credentials, the provider each was set for and the stations naming it; never their values.", Path, List),
            kit.Reads("standings", "Say whether the database of each credential answers; a login turned away is not tried again until the credential changes or is checked.", $"{Path}/standings", Standings),
            Check(kit), Set(kit), Remove(kit)
        };
    }

    private static string List(JsonElement answer) =>
        string.Concat(answer.GetProperty("credentials").EnumerateArray().Select(credential =>
        {
            string stations = string.Join(", ", credential.GetProperty("stations").EnumerateArray().Select(station => station.GetString()));
            return $"{credential.GetProperty("name").GetString()}  {CommandKit.TextOf(credential, "provider")}  {credential.GetProperty("state").GetString()}  {(stations.Length > 0 ? stations : "no station")}{Environment.NewLine}";
        }));

    private static string Standings(JsonElement answer) => string.Concat(answer.EnumerateArray().Select(Standing));

    private static string Standing(JsonElement standing) =>
        $"{standing.GetProperty("name").GetString()}  {standing.GetProperty("standing").GetString()}  {CommandKit.TextOf(standing, "detail")}{Environment.NewLine}";

    private static RouteCommand Check(CommandKit kit)
    {
        const string route = $"{OneRoute}/check";
        var name = NameArgument();
        RouteCommand command = kit.Answers(kit.SignsIn(new RouteCommand("check", "Connect now to a credential's database, and say whether it answers.", $"POST {route}") { name }));
        kit.Runs(command, async (parsed, cancel) =>
        {
            await using StudioClient client = await kit.SignedInAsync(parsed, cancel);
            await kit.WriteAsync(parsed, await client.PostAsync(StudioClient.PathOf(route, parsed.GetValue(name)!), null, cancel), Standing);
        });
        return command;
    }

    // With one provider offered there is nothing to choose; with more, the
    // command names them rather than guessing which one was meant.
    private static RouteCommand Set(CommandKit kit)
    {
        var name = NameArgument();
        var provider = new Option<string>("--provider") { Description = "The database provider the credential connects to, by its name; needed only where DataRelay offers more than one." };
        RouteCommand command = kit.Answers(kit.SignsIn(new RouteCommand(
            "set",
            "Keep a database's connection string under a name, asked without echo or read from the input; a station takes it when it is next applied.",
            $"PUT {OneRoute}") { name, provider }));
        kit.Runs(command, async (parsed, cancel) =>
        {
            await using StudioClient client = await kit.SignedInAsync(parsed, cancel);
            string credential = parsed.GetValue(name)!;
            string chosen = parsed.GetValue(provider) ?? await OnlyProviderAsync(client, cancel);
            Secret value = kit.Terminal.AskSecret($"Connection string of {credential}: ")
                ?? throw new CommandException(ExitCode.Refused, "No connection string was given, so nothing was kept.");
            var body = new { provider = chosen, value = value.Reveal() };
            await kit.WriteAsync(parsed, await client.PutAsync(StudioClient.PathOf(OneRoute, credential), body, cancel), _ =>
                $"Credential {credential.ToUpperInvariant()} is kept. A station running with an earlier value keeps it until it is applied again.{Environment.NewLine}");
        });
        return command;
    }

    private static async Task<string> OnlyProviderAsync(StudioClient client, CancellationToken cancel)
    {
        using JsonDocument list = JsonDocument.Parse(await client.GetAsync(Path, cancel));
        string[] names = [.. list.RootElement.GetProperty("providers").EnumerateArray().Select(each => each.GetProperty("name").GetString()!)];
        return names is [string only]
            ? only
            : throw new CommandException(ExitCode.Refused, $"Name the database provider with --provider: {string.Join(", ", names)}.");
    }

    private static RouteCommand Remove(CommandKit kit)
    {
        var name = NameArgument();
        RouteCommand command = kit.Answers(kit.SignsIn(new RouteCommand("remove", "Remove a credential.", $"DELETE {OneRoute}") { name }));
        kit.Runs(command, async (parsed, cancel) =>
        {
            await using StudioClient client = await kit.SignedInAsync(parsed, cancel);
            string credential = parsed.GetValue(name)!;
            await kit.WriteAsync(parsed, await client.DeleteAsync(StudioClient.PathOf(OneRoute, credential), cancel), _ =>
                $"Credential {credential.ToUpperInvariant()} is removed.{Environment.NewLine}");
        });
        return command;
    }

    private static Argument<string> NameArgument() => new("name") { Description = "The credential's name: letters, digits and underscores." };
}
