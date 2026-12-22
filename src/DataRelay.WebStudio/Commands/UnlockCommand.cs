using System.Text.Json;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Unlock;

namespace DataRelay.WebStudio.Commands;

// DataRelay unlock: the data key, kept under the administrators' passwords
// and waiting after a restart, opened with an administrator's name and
// password. The only way to unlock from a terminal: DataRelay never asks at
// its own console, started by hand or not, so this goes through the route the
// page uses, with its waits after wrong answers and its entry in the audit
// log.
public static class UnlockCommand
{
    private const string Path = "/api/unlock";

    public static RouteCommand Make(CommandKit kit)
    {
        ArgumentNullException.ThrowIfNull(kit);
        RouteCommand command = kit.Answers(new RouteCommand(
            "unlock",
            "Unlock the data key with an administrator's name and password, asked without echo, while DataRelay waits for one after a restart.",
            $"POST {Path}"));
        command.Options.Add(kit.AccountName);
        kit.Runs(command, async (parsed, cancel) =>
        {
            (StudioClient connected, JsonElement access) = await kit.ConnectAsync(cancel);
            await using StudioClient client = connected;

            // Said before a password is asked, so nobody types one in vain; the
            // route still decides.
            if (WhyNoUnlock(access) is { } why)
            {
                throw new CommandException(ExitCode.Declined, why);
            }

            string name = kit.AskName(parsed.GetValue(kit.AccountName), "Administrator: ");
            Secret password = kit.Terminal.AskPassword($"Password of {name}: ");
            await client.PostAsync(Path, new UnlockEndpoints.UnlockRequest { Name = name, Password = password.Reveal() }, cancel);
            await kit.SayAsync(parsed, "Unlocked; DataRelay is starting.");
        });
        return command;
    }

    // Only a key that waits for a password; a wait after wrong answers is the
    // route's to say, with its own words.
    private static string? WhyNoUnlock(JsonElement access) =>
        access.TryGetProperty("locked", out JsonElement locked) && locked.ValueKind == JsonValueKind.Object
            ? null
            : CommandKit.WhyNotNow(access) ?? "DataRelay's data key is not waiting for a password.";
}
