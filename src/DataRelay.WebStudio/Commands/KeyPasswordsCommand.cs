using System.Text.Json;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Unlock;

namespace DataRelay.WebStudio.Commands;

// DataRelay key-passwords: whether the data key is kept under the
// administrators' passwords, and turning that on or off, with the
// administrator's own password, as on the Backup page.
public static class KeyPasswordsCommand
{
    private const string Path = "/api/key-passwords";
    private const string OnPath = "/api/key-passwords/on";
    private const string OffPath = "/api/key-passwords/off";

    public static RouteCommand Make(CommandKit kit)
    {
        ArgumentNullException.ThrowIfNull(kit);
        return new RouteCommand("key-passwords", "Whether the data key waits for an administrator's password after every restart; turn it on or off.")
        {
            kit.Reads("status", "Say whether the key passwords are on, and whether they can be changed from here.", Path, Text),
            Change(kit, "on", OnPath, "Keep the data key under the administrators' passwords: after every restart nothing runs until one of them unlocks it (DataRelay unlock).",
                "The data key is now kept under the administrators' passwords: after a restart, nothing runs until one of them unlocks it."),
            Change(kit, "off", OffPath, "Put the data key back under the system's protection: DataRelay starts again by itself after a restart.",
                "The data key is back under the system's protection: DataRelay starts by itself after a restart.")
        };
    }

    private static RouteCommand Change(CommandKit kit, string name, string path, string description, string done)
    {
        RouteCommand command = kit.Answers(kit.SignsInByPassword(new RouteCommand(name, $"{description} Your own password signs in and confirms it.", $"POST {path}")));
        kit.Runs(command, async (parsed, cancel) =>
        {
            (StudioClient signedIn, Secret password) = await kit.SignedInByPasswordAsync(parsed, cancel);
            await using StudioClient client = signedIn;
            await client.PostAsync(path, new KeyPasswordEndpoints.PasswordRequest { Password = password.Reveal() }, cancel);
            await kit.SayAsync(parsed, done);
        });
        return command;
    }

    private static string Text(JsonElement answer)
    {
        string on = answer.GetProperty("on").GetBoolean()
            ? "The data key is kept under the administrators' passwords: after a restart, nothing runs until one of them unlocks it."
            : "The data key is under the system's protection: DataRelay starts by itself after a restart.";
        string here = answer.GetProperty("changeableHere").GetBoolean()
            ? "It can be changed from here."
            : "It can be changed only from the computer DataRelay runs on.";
        return $"{on}{Environment.NewLine}{here}{Environment.NewLine}";
    }
}
