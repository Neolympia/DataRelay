using System.CommandLine;
using System.Globalization;
using System.Text;
using System.Text.Json;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Logs;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Stations;

namespace DataRelay.WebStudio.Commands;

// DataRelay stations: the stations as the Stations page shows them, each
// saved file and what runs from it, and every change the page makes, from
// a new draft to taking a station offline.
public static class StationsCommand
{
    private const string Path = "/api/stations";
    private const string OneRoute = "/api/stations/{id}";
    private const string CompareRoute = "/api/stations/{id}/compare";
    private const string SignatureRoute = "/api/stations/{id}/signature";
    private const string DeleteRoute = "/api/stations/{id}/delete";
    private const string ApproveRoute = "/api/stations/{id}/approve";
    private const string ApplyRoute = "/api/stations/{id}/apply";
    private const string OfflineRoute = "/api/online/{name}/take-offline";
    private const string RetryRoute = "/api/online/{name}/retry";

    // Refuses invalid bytes rather than replacing them: a name altered on the
    // way in could not be noticed once the original is gone. Only UTF-8 is
    // taken, since a byte order mark would hand the reading to a decoder that
    // does replace them; the UTF-8 mark some editors write is dropped.
    private static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly (string List, string Label)[] Lists = [("errors", "problem"), ("warnings", "warning")];

    public static RouteCommand Make(CommandKit kit)
    {
        ArgumentNullException.ThrowIfNull(kit);
        return new RouteCommand("stations", "List the stations, show or compare one, save a new one as a draft, import station files, approve, apply or delete one, list its versions and go back to one, read a procedure's signature, have one try to reach its PLC again now, take a station offline, or search for devices to make one for.")
        {
            kit.Reads("list", "List the stations: each saved file, whether it runs and whether what runs differs from it.", Path, answer => string.Concat(answer.GetProperty("stations").EnumerateArray().Select(Line))),
            Show(kit), Compare(kit), Signature(kit), New(kit), Import(kit), Approve(kit), Apply(kit), VersionsCommand.Make(kit), Delete(kit), Retry(kit), TakeOffline(kit), SearchCommand.Make(kit)
        };
    }

    private static string Line(JsonElement station)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{station.GetProperty("id").GetString()}  {CommandKit.TextOf(station, "name")}  {CommandKit.TextOf(station, "endpoint")}  {station.GetProperty("transactions").GetInt32()} TX");
        bool runs = station.GetProperty("online").ValueKind == JsonValueKind.String;
        text.Append(runs ? "  online" : "  offline");
        if (station.GetProperty("differs").ValueKind == JsonValueKind.True)
        {
            text.Append(", differs from its file");
        }

        if (station.GetProperty("approval") is { ValueKind: JsonValueKind.Object } approval)
        {
            text.Append(approval.GetProperty("given") is { ValueKind: JsonValueKind.Object } given
                ? $"  approved by {given.GetProperty("by").GetString()}"
                : "  waits for approval");
        }

        if (!station.GetProperty("onDisk").GetBoolean())
        {
            text.Append("  file deleted");
        }

        int problems = station.GetProperty("errors").GetArrayLength();
        if (problems > 0)
        {
            text.Append(CultureInfo.InvariantCulture, $"  {problems} problem(s)");
        }

        return text.AppendLine().ToString();
    }

    // The saved file as it is, so it can be written to a file, changed and
    // imported again; its problems go to the error stream, apart from it.
    private static RouteCommand Show(CommandKit kit)
    {
        var id = IdArgument();
        var online = new Option<bool>("--online") { Description = "Show what runs instead of the saved file." };
        RouteCommand command = kit.Answers(kit.SignsIn(new RouteCommand("show", "Write a station's saved file, its problems on the error stream.", $"GET {OneRoute}") { id, online }));
        kit.Runs(command, async (parsed, cancel) =>
        {
            await using StudioClient client = await kit.SignedInAsync(parsed, cancel);
            string station = parsed.GetValue(id)!;
            string answer = await client.GetAsync(StudioClient.PathOf(OneRoute, station), cancel);
            if (parsed.GetValue(kit.Json))
            {
                await kit.Terminal.Out.WriteLineAsync(answer, cancel);
                return;
            }

            using JsonDocument json = JsonDocument.Parse(answer);
            string side = parsed.GetValue(online) ? "online" : "offline";
            if (json.RootElement.GetProperty(side).GetString() is not { } text)
            {
                throw new CommandException(ExitCode.Declined, side == "online" ? $"{station} does not run." : $"{station} has no saved file.");
            }

            await kit.Terminal.Out.WriteLineAsync(kit.OnScreen(text), cancel);
            if (side == "offline")
            {
                await kit.Terminal.Error.WriteAsync(Problems(json.RootElement), cancel);
            }
        });
        return command;
    }

    private static RouteCommand Compare(CommandKit kit)
    {
        var id = IdArgument();
        RouteCommand command = kit.Answers(kit.SignsIn(new RouteCommand("compare", "Show where a station's saved file differs from what runs.", $"GET {CompareRoute}") { id }));
        kit.Runs(command, async (parsed, cancel) =>
        {
            await using StudioClient client = await kit.SignedInAsync(parsed, cancel);
            await kit.WriteAsync(parsed, await client.GetAsync(StudioClient.PathOf(CompareRoute, parsed.GetValue(id)!), cancel), Differences);
        });
        return command;
    }

    private static string Differences(JsonElement answer)
    {
        var text = new StringBuilder();
        foreach (JsonElement difference in answer.GetProperty("differences").EnumerateArray())
        {
            text.AppendLine(difference.GetProperty("path").GetString());
            text.AppendLine(CultureInfo.InvariantCulture, $"  online: {CommandKit.TextOf(difference, "online")}");
            text.AppendLine(CultureInfo.InvariantCulture, $"  saved:  {CommandKit.TextOf(difference, "offline")}");
        }

        if (text.Length == 0)
        {
            text.AppendLine("The saved file and what runs are the same.");
        }

        if (answer.GetProperty("stamp").GetString() is { } stamp)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"The saved file's stamp: {stamp}");
        }

        return text.ToString();
    }

    private static RouteCommand Signature(CommandKit kit)
    {
        var id = IdArgument();
        var procedure = new Argument<string>("procedure") { Description = "The stored procedure's name, as the station's login sees it." };
        RouteCommand command = kit.Answers(kit.SignsIn(new RouteCommand(
            "signature",
            "Read a stored procedure's parameters from the station's database, with its credential.",
            $"GET {SignatureRoute}") { id, procedure }));
        kit.Runs(command, async (parsed, cancel) =>
        {
            await using StudioClient client = await kit.SignedInAsync(parsed, cancel);
            string path = $"{StudioClient.PathOf(SignatureRoute, parsed.GetValue(id)!)}?procedure={Uri.EscapeDataString(parsed.GetValue(procedure)!)}";
            await kit.WriteAsync(parsed, await client.GetAsync(path, cancel), answer => string.Concat(answer.GetProperty("parameters").EnumerateArray().Select(Parameter)));
        });
        return command;
    }

    private static string Parameter(JsonElement parameter)
    {
        string output = parameter.GetProperty("output").GetBoolean() ? "  output" : "";
        string supported = parameter.GetProperty("supported").GetBoolean() ? "" : "  not supported by DataRelay";
        return $"{parameter.GetProperty("name").GetString()}  {parameter.GetProperty("type").GetString()}{output}{supported}{Environment.NewLine}";
    }

    private static RouteCommand New(CommandKit kit)
    {
        var name = new Argument<string>("name") { Description = "The station's name; its file's is made from it." };
        var endpoint = new Option<string>("--endpoint") { Description = "Where its PLC is, as its protocol writes it." };
        var controller = new Option<string>("--controller") { Description = "The kind of PLC it is, as DataRelay configuration names it." };
        RouteCommand command = kit.Answers(kit.SignsIn(new RouteCommand("new", "Save a new station as a draft, to complete by importing its file.", $"POST {Path}") { name, endpoint, controller }));
        kit.Runs(command, async (parsed, cancel) =>
        {
            await using StudioClient client = await kit.SignedInAsync(parsed, cancel);
            var body = new StationEndpoints.NewStation(parsed.GetValue(name), parsed.GetValue(endpoint), parsed.GetValue(controller));
            await kit.WriteAsync(parsed, await client.PostAsync(Path, body, cancel), answer =>
                $"Station {answer.GetProperty("id").GetString()} is saved.{Environment.NewLine}{Problems(answer)}");
        });
        return command;
    }

    // Each file is saved as the page saves a station: under the name of its
    // file, in place of a station kept under that name. Saving changes
    // nothing that runs, and the audit log keeps what each change replaced.
    // Each file is handled on its own, so one refused leaves the others
    // done; the original goes once DataRelay has kept the station, so the
    // plant's configuration does not stay readable beside its sealed copy,
    // and what is refused is left exactly as it was.
    private static RouteCommand Import(CommandKit kit)
    {
        var from = new Argument<string>("file | folder") { Description = "A station file, or a folder whose .json files are stations." };
        RouteCommand command = kit.Answers(kit.SignsIn(new RouteCommand(
            "import",
            "Save station files, each under its file's name and in place of a station of that name, then delete them.",
            $"PUT {OneRoute}") { from }));
        kit.Runs(command, async (parsed, cancel) =>
        {
            string place = parsed.GetValue(from)!;
            (string Given, string Plain)[] files;
            try
            {
                string[] given = Directory.Exists(place) ? Directory.GetFiles(place, "*.json")
                    : File.Exists(place) ? [place]
                    : throw new CommandException(ExitCode.Refused, $"{place} is neither a file nor a folder.");
                Array.Sort(given, StringComparer.Ordinal);

                // Before the password is asked: whoever controls the folder
                // could put another in its place while the command waits.
                files = [.. given.Select(file => (file, PlainPath.Of(file)))];
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A folder mounted into a container is often owned by
                // another account than the one DataRelay runs as.
                throw new CommandException(ExitCode.Refused, $"{place} cannot be read: {exception.Message}");
            }

            // A folder with nothing to bring in is most likely a wrong path,
            // which a success would hide.
            if (files.Length == 0)
            {
                throw new CommandException(ExitCode.Refused, $"{place} holds no .json file.");
            }

            await using StudioClient client = await kit.SignedInAsync(parsed, cancel);
            int exit = ExitCode.Done;
            foreach ((string given, string plain) in files)
            {
                int done = await ImportAsync(kit, parsed, client, given, plain, cancel);
                exit = exit == ExitCode.Done ? done : exit;
            }

            if (exit != ExitCode.Done)
            {
                throw new CommandException(exit, "Not every file came in whole: see above.");
            }
        });
        return command;
    }

    // The exit code of one file: Done when it came in and its original is
    // gone. A name another station also has is saved, as the page saves it,
    // but fails the command: neither can be applied while both have it.
    private static async Task<int> ImportAsync(CommandKit kit, ParseResult parsed, StudioClient client, string given, string plain, CancellationToken cancel)
    {
        TextWriter report = kit.Terminal.Error;
        string file = VisibleText.Of(given);
        JsonElement station;
        try
        {
            PlainPath.Check(plain);
            using var reader = new StreamReader(plain, Strict, detectEncodingFromByteOrderMarks: false);
            using JsonDocument json = JsonDocument.Parse((await reader.ReadToEndAsync(cancel)).TrimStart(PipedLine.ByteOrderMark));
            station = json.RootElement.Clone();
        }
        catch (DecoderFallbackException exception)
        {
            await report.WriteLineAsync($"{file}: not imported, it is not UTF-8 text: {VisibleText.Of(exception.Message)}", cancel);
            return ExitCode.Refused;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            await report.WriteLineAsync($"{file}: not imported, it cannot be read: {VisibleText.Of(exception.Message)}", cancel);
            return ExitCode.Refused;
        }
        catch (JsonException exception)
        {
            await report.WriteLineAsync($"{file}: not imported, it is not JSON: {VisibleText.Of(exception.Message)}", cancel);
            return ExitCode.Refused;
        }

        string id = System.IO.Path.GetFileNameWithoutExtension(given);
        string answer;
        try
        {
            answer = await client.PutAsync(StudioClient.PathOf(OneRoute, id), station, cancel);
        }
        catch (CommandException refused) when (refused.ExitCode == ExitCode.Declined)
        {
            await report.WriteLineAsync($"{file}: not imported. {VisibleText.Lines(refused.Message)}", cancel);
            return ExitCode.Declined;
        }

        using JsonDocument saved = JsonDocument.Parse(answer);
        bool clash = saved.RootElement.GetProperty("errors").EnumerateArray()
            .Any(problem => problem.GetProperty("code").GetString() == StationCodes.StationNameClash);
        string? left = Removed(plain);
        // The station is saved by now: what was done, and a file left
        // readable, is said whole even after Ctrl+C.
        if (parsed.GetValue(kit.Json))
        {
            await kit.Terminal.Out.WriteLineAsync(answer, CancellationToken.None);
        }
        else
        {
            await kit.Terminal.Out.WriteAsync($"{file}: saved as {VisibleText.Of(id)}.{Environment.NewLine}{Problems(saved.RootElement)}", CancellationToken.None);
        }

        if (left is not null)
        {
            await report.WriteLineAsync($"{file}: saved, but it could not be deleted and is still readable: delete it by hand ({left}).", CancellationToken.None);
            return ExitCode.Fault;
        }

        return clash ? ExitCode.Declined : ExitCode.Done;
    }

    // Why the file is still there, or null once it is gone.
    private static string? Removed(string file)
    {
        try
        {
            PlainPath.Delete(file);
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return VisibleText.Of(exception.Message);
        }
    }

    // The stamp is asked for rather than read here: read here, it would be
    // that of a file nobody looked at.
    private static RouteCommand Approve(CommandKit kit)
    {
        var id = IdArgument();
        Option<string> stamp = StampOption();
        RouteCommand command = kit.Answers(kit.SignsIn(new RouteCommand("approve", "Approve a saved file somebody else saved, so it can be applied while four eyes are on.", $"POST {ApproveRoute}") { id, stamp }));
        kit.Runs(command, async (parsed, cancel) =>
        {
            await using StudioClient client = await kit.SignedInAsync(parsed, cancel);
            string named = parsed.GetValue(id)!;
            string answer = await client.PostAsync(StudioClient.PathOf(ApproveRoute, named), new StationEndpoints.ApproveRequest(parsed.GetValue(stamp)), cancel);
            await kit.WriteAsync(parsed, answer, _ => $"{named} is approved.{Environment.NewLine}");
        });
        return command;
    }

    private static Option<string> StampOption() =>
        new("--stamp") { Description = "The stamp of the saved file you looked at, as DataRelay stations compare shows it." };

    private static RouteCommand Apply(CommandKit kit) =>
        Change(kit, "apply", "Apply a station's saved file: the station runs from it, in place of what ran.", ApplyRoute, IdArgument(), "is applied", stamp: StampOption());

    private static RouteCommand Delete(CommandKit kit) =>
        Change(kit, "delete", "Delete a station's saved file; what runs from it keeps running until it is taken offline.", DeleteRoute, IdArgument(), "has its file deleted");

    private static RouteCommand TakeOffline(CommandKit kit) =>
        Change(kit, "take-offline", "Stop a running station; its saved file stays.", OfflineRoute, new Argument<string>("name") { Description = "The running station's name." }, "is offline");

    // Only when the station tries changes, so no reason is asked.
    private static RouteCommand Retry(CommandKit kit)
    {
        var station = new Argument<string>("name") { Description = "The running station's name." };
        RouteCommand command = kit.Answers(kit.SignsIn(new RouteCommand("retry", "Have a running station that waits to reach its PLC try again now.", $"POST {RetryRoute}") { station }));
        kit.Runs(command, async (parsed, cancel) =>
        {
            await using StudioClient client = await kit.SignedInAsync(parsed, cancel);
            string named = parsed.GetValue(station)!;
            string answer = await client.PostAsync(StudioClient.PathOf(RetryRoute, named), null, cancel);
            await kit.WriteAsync(parsed, answer, _ => $"{named} tries again now.{Environment.NewLine}");
        });
        return command;
    }

    // A change to what runs, or the end of a file, carries the reason the
    // audit log keeps; whether one is needed is the route's to say. version is
    // for a route that takes one after the station, stamp for one that acts on
    // the saved file somebody looked at.
    internal static RouteCommand Change(CommandKit kit, string name, string description, string route, Argument<string> station, string outcome, Argument<int>? version = null, Option<string>? stamp = null)
    {
        var reason = new Option<string>("--reason") { Description = "Why, for the audit log." };
        RouteCommand command = kit.Answers(kit.SignsIn(new RouteCommand(name, description, $"POST {route}") { station, reason }));
        if (version is not null)
        {
            command.Arguments.Add(version);
        }

        if (stamp is not null)
        {
            command.Options.Add(stamp);
        }

        kit.Runs(command, async (parsed, cancel) =>
        {
            await using StudioClient client = await kit.SignedInAsync(parsed, cancel);
            string named = parsed.GetValue(station)!;
            string path = version is null
                ? StudioClient.PathOf(route, named)
                : StudioClient.PathOf(route, named, parsed.GetValue(version).ToString(CultureInfo.InvariantCulture));
            string? why = parsed.GetValue(reason);
            object body = stamp is null ? new ChangeReason(why) : new StationEndpoints.ApplyRequest(why, parsed.GetValue(stamp));
            string answer = await client.PostAsync(path, body, cancel);
            await kit.WriteAsync(parsed, answer, done => $"{named} {outcome}{AsVersion(done)}.{Environment.NewLine}{Problems(done)}");
        });
        return command;
    }

    // The number a change that put a station to work gave it.
    private static string AsVersion(JsonElement done) =>
        done.TryGetProperty("version", out JsonElement version) && version.ValueKind == JsonValueKind.Number
            ? string.Create(CultureInfo.InvariantCulture, $" as version {version.GetInt32()}")
            : string.Empty;

    internal static Argument<string> IdArgument() => new("id") { Description = "The station's id, as DataRelay stations list shows it." };

    // A change's problems and warnings, one a line, below what was done.
    private static string Problems(JsonElement answer)
    {
        var text = new StringBuilder();
        foreach ((string list, string label) in Lists)
        {
            if (answer.TryGetProperty(list, out JsonElement problems) && problems.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement problem in problems.EnumerateArray())
                {
                    text.AppendLine(CultureInfo.InvariantCulture, $"  {label}: {StudioClient.Problem(problem)}");
                }
            }
        }

        return text.ToString();
    }
}
