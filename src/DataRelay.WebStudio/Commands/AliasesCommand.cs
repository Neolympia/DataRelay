using System.CommandLine;
using System.Text;
using System.Text.Json;
using DataRelay.WebStudio.Aliases;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Commands;

// DataRelay aliases: process log lines written out with each alias's value
// beside it, told back by the running DataRelay as its Log aliases page does, and
// recorded in the audit log the same way. The lines come from a file, or
// from the input once the sign-in's answers are read from it; they are sent
// a part at a time, each within what the route takes, so a whole journal
// goes through as it is read.
public static class AliasesCommand
{
    private const string Path = "/api/aliases/translate";

    // What a part's text may take of the request, the rest being the
    // object around it.
    private const int PartBytes = AliasesEndpoints.MaxBodyBytes - 1024;

    public static RouteCommand Make(CommandKit kit)
    {
        ArgumentNullException.ThrowIfNull(kit);
        var file = new Argument<FileInfo?>("file") { Description = "The file of log lines; without it, the lines are read from the input.", Arity = ArgumentArity.ZeroOrOne };
        RouteCommand command = kit.SignsIn(new RouteCommand(
            "aliases",
            "Write log lines out with each alias's value beside it; every alias told back is recorded in the audit log.",
            $"POST {Path}") { file });
        kit.Runs(command, async (parsed, cancel) =>
        {
            using TextReader? named = parsed.GetValue(file) is { } path ? Opened(path.FullName) : null;
            await using StudioClient client = await kit.SignedInAsync(parsed, cancel);
            TextReader lines = named ?? kit.Terminal.In;
            var part = new StringBuilder();
            int bytes = 0;
            for (string? line = PipedLine.Read(lines); line is not null; line = await lines.ReadLineAsync(cancel))
            {
                int size = JsonEncodedText.Encode(line).EncodedUtf8Bytes.Length + 4;
                if (size > PartBytes)
                {
                    throw new CommandException(ExitCode.Refused, "A line of the input is longer than DataRelay tells back at once.");
                }

                if (bytes + size > PartBytes)
                {
                    await TellAsync(kit, client, part, cancel);
                    bytes = 0;
                }

                part.Append(line).Append(Environment.NewLine);
                bytes += size;
            }

            await TellAsync(kit, client, part, cancel);
        });
        return command;
    }

    // Opened before anything is asked, so nobody signs in for a file that is
    // not there.
    private static StreamReader Opened(string path)
    {
        try
        {
            return new StreamReader(path, Encoding.UTF8);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new CommandException(ExitCode.Refused, $"The log file {path} does not exist.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new CommandException(ExitCode.Refused, $"The log file {path} cannot be read: {exception.Message}");
        }
    }

    private static async Task TellAsync(CommandKit kit, StudioClient client, StringBuilder part, CancellationToken cancel)
    {
        if (part.Length == 0)
        {
            return;
        }

        var body = new AliasesEndpoints.TranslateRequest { Text = part.ToString() };
        part.Clear();
        using JsonDocument answer = JsonDocument.Parse(await client.PostAsync(Path, body, cancel));
        await kit.Terminal.Out.WriteAsync(kit.OnScreen(answer.RootElement.GetProperty("text").GetString()!), cancel);
    }
}
