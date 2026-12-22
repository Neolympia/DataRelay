using System.Text.Json;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.StartOver;

namespace DataRelay.WebStudio.Commands;

// DataRelay start-over: with a data key that will not open and no key copy,
// everything kept under it set aside, and the key, for a new installation,
// through the route the page served meanwhile uses. Done by the running
// process, so the new key is made under the account DataRelay runs as, which
// alone can open it. Over the local channel the route asks for no code from
// the data folder: whoever reaches the channel can read it.
public static class StartOverCommand
{
    private const string Path = "/api/lost-key/start-over";

    public static RouteCommand Make(CommandKit kit)
    {
        ArgumentNullException.ThrowIfNull(kit);
        RouteCommand command = kit.Answers(new RouteCommand(
            "start-over",
            "With a data key that will not open and no key copy, set aside everything kept under it and start as a new installation.",
            $"POST {Path}"));
        kit.Runs(command, async (parsed, cancel) =>
        {
            (StudioClient connected, JsonElement access) = await kit.ConnectAsync(cancel);
            await using StudioClient client = connected;
            if (!CommandKit.KeyIsLost(access))
            {
                throw new CommandException(ExitCode.Declined, CommandKit.WhyNotNow(access) ?? "DataRelay's data key opens, so there is nothing to start over from.");
            }

            await kit.KeyReplacedAsync(parsed, await client.PostAsync(Path, new LostKeyEndpoints.StartOverRequest(Code: null), cancel), folder =>
                $"Everything kept under the old key, and the key, is set aside in {folder}. Start DataRelay again, then make the first account with DataRelay setup.");
        });
        return command;
    }
}
