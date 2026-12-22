using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;

namespace DataRelay.WebStudio.Commands;

// DataRelay password: one's own password, changed with the current one, as
// under My account; an administrator's slot of the data key follows.
public static class PasswordCommand
{
    private const string Path = "/api/access/password";

    public static RouteCommand Make(CommandKit kit)
    {
        ArgumentNullException.ThrowIfNull(kit);
        RouteCommand command = kit.Answers(kit.SignsInByPassword(new RouteCommand(
            "password",
            "Change your own password: the current one signs in, the new one is asked twice, without echo.",
            $"POST {Path}")));
        kit.Runs(command, async (parsed, cancel) =>
        {
            (StudioClient signedIn, Secret current) = await kit.SignedInByPasswordAsync(parsed, cancel);
            await using StudioClient client = signedIn;
            Secret chosen = kit.Terminal.AskNewSecret("New password: ", "New password, again: ");
            await client.PostAsync(Path, new UserEndpoints.OwnPassword(current.Reveal(), chosen.Reveal()), cancel);
            await kit.SayAsync(parsed, "Your password is changed; your other sessions are closed.");
        });
        return command;
    }
}
